using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Compiler;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Pool;

namespace Saesentsessis.Editor.Json.Schema.Importing
{
	[BurstCompile]
	[ScriptedImporter(15, "uvjsonschema")]
	public class JsonSchemaImporter : ScriptedImporter
	{
		private const int TrailingByteOffset = 8;
		
		[SerializeField] private bool produceSymbolsAsset = true;
		[SerializeField, HideInInspector] private List<EditorSchemaDependency> references;

		private static unsafe string[] GatherDependenciesFromSourceFile(string path)
		{
			const ulong EightRMagic = 0x7272727272727272;
			// 'e'(0x65) 'f'(0x66) 'e'(0x65) 'r'(0x72) 'e'(0x65) 'n'(0x6e) 'c'(0x63) 'e'(0x65)
			const ulong ReferenceMagic = 0x65636E6572656665;
			// 's'(0x73), ':'(0x3a)
			const ushort ReferencesEndingMagic = 0x3A73;
			// 'g'(0x67), 'u'(0x75), 'i'(0x69), 'd'(0x64)
			const uint GuidMagic = 0x64697567;
			// ':'(0x3a), ' '(0x20)
			const ushort GuidEndingMagic = 0x203A;
			
			const ulong LowMask = 0x0101010101010101;
			const ulong HighMask = 0x8080808080808080;
			
			var metaPath = path + ".meta";
			
			if (File.Exists(metaPath) == false)
				return Array.Empty<string>();

			string[] result;
			var dependencies = ListPool<string>.Get();

			// Reading the meta file as raw text is the safest way to extract GUIDs 
			// without triggering AssetDatabase load loops during the pre-import phase.
			try
			{
				using var stream = File.Open(metaPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

				using var data = new NativeArray<byte>((int)stream.Length + TrailingByteOffset, Allocator.Temp,
					NativeArrayOptions.UninitializedMemory);
				ClearTrailingBytes(data, TrailingByteOffset);

				var length = ReadTillTheEnd(stream, data);

				var ptr = (byte*)data.GetUnsafePtr();
				var endPtr = ptr + length - 11; // 11 is the exact byte length of "references:"
				byte* refBlockPtr = null;

				while (ptr < endPtr)
				{
					var block = *(ulong*)ptr;
					var xor = block ^ EightRMagic;
					
					// Standard SWAR Zero-Byte Detection: identifies exactly which byte in the ulong became 0x00
					var hasR = (xor - LowMask) & ~xor & HighMask;

					if (hasR == 0)
					{
						ptr += 8;
						continue;
					}
					
					var offset = math.tzcnt(hasR) >> 3;
					var match = ptr + offset;
					
					if (match <= endPtr && 
					    *(ulong*)(match + 1) == ReferenceMagic &&
					    *(ushort*)(match + 9) == ReferencesEndingMagic)
					{
						refBlockPtr = match + 11; // Advance pointer exactly past the colon
						break;
					}
               
					ptr += offset + 1;
				}
				
				if (refBlockPtr == null)
					return Array.Empty<string>();
				
				var lineStartPtr = refBlockPtr;
				var realEnd = (byte*)data.GetUnsafePtr() + length;
				
				while (lineStartPtr < realEnd)
				{
					// Skip empty lines or stray carriage returns (CRLF)
					if (*lineStartPtr == '\r' || *lineStartPtr == '\n')
					{
					   lineStartPtr++;
					   continue;
					}

					// In YAML, root keys have 0 indentation.
					// If a line starts with a letter, we've left the indented "references:" block (e.g. hitting "labels:").
					if (ParsingUtils.IsAsciiLetter(*lineStartPtr)) 
						break;

					// Find the end of the current line
					var lineEndPtr = lineStartPtr;
					while (lineEndPtr < realEnd && *lineEndPtr != '\n') 
					   lineEndPtr++;

					// We know this line belongs to the references block. Scan it for "guid: "
					var scanPtr = lineStartPtr;
					var scanEndPtr = lineEndPtr - 38; // 6 bytes for "guid: " + 32 bytes for the GUID string

					while (scanPtr <= scanEndPtr)
					{
					   // "guid" -> Little Endian uint: 0x64697567 
					   // ": "   -> Little Endian ushort: 0x203A
					   if (*(uint*)scanPtr != GuidMagic || *(ushort*)(scanPtr + 4) != GuidEndingMagic)
					   {
						   scanPtr++;
						   continue;
					   }
					   
					   var guidString = Encoding.UTF8.GetString(scanPtr + 6, 32);

					   if (GUID.TryParse(guidString, out var guid) == false || guid == default)
						   break;
					   
					   var dependencyPath = AssetDatabase.GUIDToAssetPath(guid);
					   
					   if (string.IsNullOrEmpty(dependencyPath))
						   break;
					   
				       dependencies.Add(dependencyPath);
				       break; // Move to the next line
					}

					lineStartPtr = lineEndPtr + 1;
				}

				result = dependencies.ToArray();
			}
			catch (Exception ex)
			{
				// Failsafe: If meta file is locked by the OS, fail gracefully.
				result = Array.Empty<string>();
				
				Debug.LogException(ex);
			}
			finally
			{
				ListPool<string>.Release(dependencies);
			}

			return result;
		}

		public override void OnImportAsset(AssetImportContext ctx)
		{
			references ??= new List<EditorSchemaDependency>();
			
			using var stream = File.Open(ctx.assetPath, FileMode.Open, FileAccess.Read, FileShare.Read);
			
			if (stream.Length > int.MaxValue / 2)
			{
				ctx.LogImportError($"Unable to parse file at path \"{ctx.assetPath}\": file is too large! Are you sure that it's a json schema?");
				return;
			}
			
			using var dataBuffer = ReadFile(stream, out var text);

			var tags = new FileTags(text, Allocator.Temp);

			try
			{
				var otherFiles = new UnsafeList<RangeInt>(16, Allocator.Temp);
				FindReferencesToOtherFiles(text, in tags, ref otherFiles);

				var names = new HashSet<string>(otherFiles.Length * 2);

				foreach (var range in otherFiles)
					names.Add(Encoding.UTF8.GetString(text.AsReadOnlySpan().Slice(range.start, range.length)));

				otherFiles.Dispose();
				SyncDependencies(references, names);
			}
			catch (Exception ex)
			{
				tags.Dispose();

				ctx.LogImportError(ex.Message, ctx.mainObject);
				return;
			}

			if (HasUnresolvedDependencies(references, ctx))
			{
				tags.Dispose();

				ctx.LogImportWarning("Found unresolved dependencies. Assign them to finish importing.", ctx.mainObject);
				ctx.SetMainObject(null);
				return;
			}

			var importContext = new NativeJsonSchema.ImportContext(32, 256, Allocator.TempJob);
			var symbolsContext = produceSymbolsAsset ? new SymbolsContext(128, 16, Allocator.Temp) : default;

			var files = new Dictionary<GUID, int>
			{
				[AssetDatabase.GUIDFromAssetPath(ctx.assetPath)] = FileBeingCompiled
			};

			try
			{
				if (CompileFile(ctx, this, text, in tags, files, ref importContext, ref symbolsContext, out _) == false)
					return;

				var instance = ScriptableObject.CreateInstance<JsonSchemaDataBlob>();
				instance.name = Path.GetFileNameWithoutExtension(ctx.assetPath);

				JsonSchemaDataBlobWriter.Write(in importContext, instance);
				ctx.AddObjectToAsset("MainAsset", instance);
				ctx.SetMainObject(instance);

				if (produceSymbolsAsset == false)
					return;

				// Without any names too: its Inspector shows those of the schema
				var symbolsInstance = ScriptableObject.CreateInstance<JsonSchemaSymbolsDataBlob>();
				symbolsInstance.name = $"{instance.name} Symbols";

				PushDataBlob(ref symbolsContext, symbolsInstance);
				ctx.AddObjectToAsset("SymbolsAsset", symbolsInstance);
			}
			finally
			{
				symbolsContext.Dispose();
				tags.Dispose();
				importContext.Dispose();
			}
		}

		/// <summary>Compiles the files that a file refers to, each once, and then the file itself.</summary>
		/// <param name="files">The root node of every file so far, or one of the two values below.</param>
		private static unsafe bool CompileFile(
			AssetImportContext context,
			JsonSchemaImporter importer,
			NativeArray<byte> text,
			in FileTags tags,
			Dictionary<GUID, int> files,
			ref NativeJsonSchema.ImportContext importContext,
			ref SymbolsContext symbolsContext,
			out int rootNodeIndex)
		{
			var result = true;
			rootNodeIndex = NativeJsonSchema.InvalidNodeIndex;

			// Every broken file is reported, not only the first
			foreach (var reference in importer.references)
			{
				if (CompileReference(context, importer, reference, files, ref importContext, ref symbolsContext) == false)
					result = false;
			}

			if (result == false)
				return false;

			// Names belong to one file: this one starts with those of its references, and adds its own anchors
			importContext.AnchorHashToNodeIndexMap.Clear();

			foreach (var reference in importer.references)
				importContext.AnchorHashToNodeIndexMap[StringUtils.CalculateFNV1aHash(reference.alias.AsSpan())] =
					files[GuidOf(reference)];

			importContext.OperationResult.Value = default;
			NativeJsonSchema.Traverse(text, ref importContext);

			var operationResult = importContext.OperationResult.Value;

			if (operationResult.ErrorCode != JsonOperationError.None)
			{
				var message = operationResult.ToFixedString((byte*)text.GetUnsafeReadOnlyPtr(), text.Length);
				LogError(context, importer, message.ConvertToString());
				return false;
			}

			if (symbolsContext.IsCreated)
				AppendSymbols(text, in tags, importContext.AnchorHashToNodeIndexMap, ref symbolsContext);

			rootNodeIndex = importContext.Nodes.Length - 1;
			return true;
		}

		private const int FileBeingCompiled = -1;
		private const int FileFailed = -2;

		private static bool CompileReference(
			AssetImportContext context,
			JsonSchemaImporter importer,
			in EditorSchemaDependency reference,
			Dictionary<GUID, int> files,
			ref NativeJsonSchema.ImportContext importContext,
			ref SymbolsContext symbolsContext)
		{
			var guid = GuidOf(reference);

			if (guid.Empty())
			{
				LogError(context, importer, $"No schema is assigned to the reference \"{reference.alias}\".");
				return false;
			}

			if (files.TryGetValue(guid, out var nodeIndex))
			{
				if (nodeIndex == FileBeingCompiled)
					LogError(context, importer, $"The reference \"{reference.alias}\" leads back to a schema that needs this one. " +
						"Move the shared part to a file of its own, or use #anchor and #ref in one file.");

				return nodeIndex >= 0;
			}

			// Unless it compiles
			files[guid] = FileFailed;

			var path = AssetDatabase.GUIDToAssetPath(guid);

			if (string.IsNullOrEmpty(path) || File.Exists(path) == false)
			{
				LogError(context, importer, $"The schema assigned to the reference \"{reference.alias}\" is missing.");
				return false;
			}

			var anyImporter = GetAtPath(path);

			if (anyImporter == null)
			{
				LogError(context, importer, $"The schema assigned to the reference \"{reference.alias}\" isn't imported: \"{path}\".");
				return false;
			}

			// ToDo: add support for import of json schema assets
			if (anyImporter is not JsonSchemaImporter nestedImporter)
			{
				LogError(context, importer, $"The reference \"{reference.alias}\" must be a .uvjsonschema file, not \"{path}\".");
				return false;
			}

			files[guid] = FileBeingCompiled;
			nestedImporter.references ??= new List<EditorSchemaDependency>();

			using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
			using var dataBuffer = ReadFile(stream, out var text);

			// Only the symbols need them here
			var tags = symbolsContext.IsCreated ? new FileTags(text, Allocator.Temp) : default;
			var isCompiled = CompileFile(context, nestedImporter, text, in tags, files, ref importContext, ref symbolsContext, out nodeIndex);
			tags.Dispose();

			files[guid] = isCompiled ? nodeIndex : FileFailed;
			return isCompiled;
		}

		private static GUID GuidOf(in EditorSchemaDependency reference)
		{
			return AssetDatabase.TryGetGUIDAndLocalFileIdentifier(reference.target, out var text, out _) &&
			       GUID.TryParse(text, out var guid)
				? guid
				: default;
		}

		private static void LogError(AssetImportContext context, JsonSchemaImporter importer, string message)
		{
			var name = Path.GetFileNameWithoutExtension(importer.assetPath);
			var source = importer.assetPath == context.assetPath
				? name
				: $"{name}, used by {Path.GetFileNameWithoutExtension(context.assetPath)}";

			context.LogImportError($"[{source}] {message}", importer);
		}

		// Names of nodes only: the schema itself has the text of its keys
		private static void AppendSymbols(NativeArray<byte> text, in FileTags tags, NativeHashMap<int, int> anchorHashToNodeIndexMap,
			ref SymbolsContext symbolsContext)
		{
			AppendNames(in text, in tags.Anchors, ref symbolsContext);
			AppendNames(in text, in tags.References, ref symbolsContext);

			AppendNodeNames(in text, in tags.Anchors, in anchorHashToNodeIndexMap, ref symbolsContext);
			AppendNodeNames(in text, in tags.References, in anchorHashToNodeIndexMap, ref symbolsContext);
		}

		// A node can have several names, because equal nodes are stored once: the first one stays
		[BurstCompile(DisableSafetyChecks = true)]
		private static unsafe void AppendNodeNames(in NativeArray<byte> text, in UnsafeList<RangeInt> names,
			in NativeHashMap<int, int> anchorHashToNodeIndexMap, ref SymbolsContext symbolsContext)
		{
			var textPtr = (byte*)text.GetUnsafeReadOnlyPtr();

			foreach (var range in names)
			{
				var hash = StringUtils.CalculateFNV1aHash(new ReadOnlySpan<byte>(textPtr + range.start, range.length));

				if (anchorHashToNodeIndexMap.TryGetValue(hash, out var nodeIndex) && nodeIndex >= 0 &&
				    symbolsContext.NamedNodes.Add(nodeIndex))
					symbolsContext.NodeNames.Add(new int2(nodeIndex, hash));
			}
		}

		[BurstCompile(DisableSafetyChecks = true)]
		private static unsafe void AppendNames(in NativeArray<byte> text, in UnsafeList<RangeInt> names, ref SymbolsContext context)
		{
			var textPtr = (byte*)text.GetUnsafeReadOnlyPtr();

			foreach (var range in names)
			{
				var name = new ReadOnlySpan<byte>(textPtr + range.start, range.length);
				context.Append(textPtr + range.start, range.length, StringUtils.CalculateFNV1aHash(name));
			}
		}

		private static unsafe void PushDataBlob(ref SymbolsContext symbolsContext, JsonSchemaSymbolsDataBlob blob)
		{
			ref var ranges = ref symbolsContext.Ranges;
			ref var nodeNames = ref symbolsContext.NodeNames;

			var text = new UnsafeList<byte>(symbolsContext.Text.Length, Allocator.TempJob);
			SchemaTextCompactor.Compact(symbolsContext.Text.GetUnsafePtr(), ref ranges, ref text);

			var rangesByteSize = (long)ranges.Length * sizeof(RangeInt);
			var nodeNamesByteSize = (long)nodeNames.Length * sizeof(int2);

			// ToDo: on .NET 5+, we can allocate GC block without zeroing it out with GC.AllocateUninitializedArray<T>(length)
			var data = new byte[sizeof(int) * 2 + rangesByteSize + nodeNamesByteSize + text.Length];

			fixed (byte* dataPtr = data)
			{
				((int*)dataPtr)[0] = ranges.Length;
				((int*)dataPtr)[1] = nodeNames.Length;
				var currentPtr = dataPtr + sizeof(int) * 2;

				UnsafeUtility.MemCpy(currentPtr, ranges.Ptr, rangesByteSize);
				currentPtr += rangesByteSize;

				UnsafeUtility.MemCpy(currentPtr, nodeNames.Ptr, nodeNamesByteSize);
				currentPtr += nodeNamesByteSize;

				UnsafeUtility.MemCpy(currentPtr, text.Ptr, text.Length);
			}

			text.Dispose();

			blob.InjectData(data);
		}
		
		// Those to names that the file doesn't declare itself
		[BurstCompile(DisableSafetyChecks = true)]
		private static void FindReferencesToOtherFiles(in NativeArray<byte> text, in FileTags tags, ref UnsafeList<RangeInt> result)
		{
			using var anchorSet = new UnsafeHashSet<int>(tags.Anchors.Length, Allocator.Temp);

			foreach (var range in tags.Anchors)
				anchorSet.Add(StringUtils.CalculateFNV1aHash(text.AsReadOnlySpan().Slice(range.start, range.length)));

			foreach (var range in tags.References)
			{
				if (anchorSet.Contains(StringUtils.CalculateFNV1aHash(text.AsReadOnlySpan().Slice(range.start, range.length))) == false)
					result.Add(range);
			}
		}

		private static void SyncDependencies(IList<EditorSchemaDependency> dependencies, HashSet<string> aliases)
		{
			// Remove old dependencies
			for (var i = dependencies.Count - 1; i >= 0; i--)
			{
				var dependency = dependencies[i];

				if (aliases.Contains(dependency.alias))
					continue;

				var lastIndex = dependencies.Count - 1;
				dependencies[i] = dependencies[lastIndex];
				dependencies.RemoveAt(lastIndex);
			}

			var length = dependencies.Count;
			
			// Add new dependencies
			foreach (var alias in aliases)
			{
				if (HasDependency(alias))
					continue;
				
				dependencies.Add(new EditorSchemaDependency { alias = alias });
			}
			return;

			bool HasDependency(string alias)
			{
				for (var i = length - 1; i >= 0; i--)
					if (dependencies[i].alias == alias)
						return true;

				return false;
			}
		}

		private static bool HasUnresolvedDependencies(IReadOnlyList<EditorSchemaDependency> dependencies, AssetImportContext ctx)
		{
			var result = false;
			
			foreach (var dependency in dependencies)
			{
				if (dependency.target.isSet == false)
				{
					ctx.LogImportWarning("Found unresolved dependency: " + dependency.alias);
					result = true;
					continue;
				}

				if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(dependency.target, out var guidString, out _)
				    && GUID.TryParse(guidString, out var guid) && guid != default)
				{
					ctx.DependsOnArtifact(guid);
					continue;
				}

				ctx.LogImportWarning("Found unresolved dependency: " + dependency.alias);
				result = true;
			}
			
			return result;
		}
		
		/// <param name="text">The part of the result that holds the file's text, without a byte-order mark.</param>
		private static NativeArray<byte> ReadFile(FileStream stream, out NativeArray<byte> text)
		{
			// The extra bytes are for the parts of the scans that read 8 bytes at a time
			var data = new NativeArray<byte>((int)stream.Length + TrailingByteOffset, Allocator.Temp,
				NativeArrayOptions.UninitializedMemory);
			ClearTrailingBytes(data, TrailingByteOffset);

			var length = ReadTillTheEnd(stream, data);
			var start = length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? 3 : 0;

			text = data.GetSubArray(start, length - start);
			return data;
		}

		private static int ReadTillTheEnd(FileStream stream, NativeArray<byte> dataBuffer)
		{
			var expectedLength = (int)stream.Length;
			var length = stream.Read(dataBuffer.AsSpan());

			while (length < expectedLength)
			{
				var bytesRead = stream.Read(dataBuffer.AsSpan()[length..]);
				
				if (bytesRead == 0)
					break;
				
				length += bytesRead;
			}

			return length;
		}
		
		[BurstCompile(DisableSafetyChecks = true)]
		private static unsafe void ClearTrailingBytes<T>(in NativeArray<T> array, long length) where T : unmanaged
		{
			var bytePtr = (byte*)NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(array);
			
			UnsafeUtility.MemClear(bytePtr + array.Length - length, length);
		}

		/// <summary>The names in every #anchor and #ref of a file.</summary>
		private struct FileTags : IDisposable
		{
			public UnsafeList<RangeInt> Anchors;
			public UnsafeList<RangeInt> References;

			public FileTags(NativeArray<byte> text, Allocator allocator)
			{
				Anchors = new UnsafeList<RangeInt>(16, allocator);
				References = new UnsafeList<RangeInt>(16, allocator);

				JsonUtils.ExtractTags(text, ref References, ref Anchors);
			}

			public void Dispose()
			{
				Anchors.Dispose();
				References.Dispose();
			}
		}

		private struct SymbolsContext : IDisposable
		{
			public UnsafeText Text;
			public UnsafeList<RangeInt> Ranges;
			public UnsafeHashSet<int> RangeHashes;

			// Node index and the hash of its name
			public UnsafeList<int2> NodeNames;
			public UnsafeHashSet<int> NamedNodes;

			public bool IsCreated => Text.IsCreated;

			public SymbolsContext(int textCapacity, int rangesCapacity, Allocator allocator)
			{
				Text = new UnsafeText(textCapacity, allocator);
				Ranges = new UnsafeList<RangeInt>(rangesCapacity, allocator);
				RangeHashes = new UnsafeHashSet<int>(rangesCapacity, allocator);
				NodeNames = new UnsafeList<int2>(rangesCapacity, allocator);
				NamedNodes = new UnsafeHashSet<int>(rangesCapacity, allocator);
			}

			/// <summary>Unless a name with that hash is here already.</summary>
			public unsafe void Append(byte* name, int length, int hash)
			{
				if (RangeHashes.Add(hash) == false)
					return;

				var textLength = Text.Length;

				if (Text.Capacity < textLength + length)
					Text.Capacity = math.max(Text.Capacity * 2, textLength + length);

				// Only now: growing the text moves it
				UnsafeUtility.MemCpy(Text.GetUnsafePtr() + textLength, name, length);
				Text.Length += length;

				Ranges.Add(new RangeInt(textLength, length));
			}

			public void Dispose()
			{
				Text.Dispose();
				Ranges.Dispose();
				RangeHashes.Dispose();
				NodeNames.Dispose();
				NamedNodes.Dispose();
			}
		}
	}
}