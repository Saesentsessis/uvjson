using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Runtime;
using Saesentsessis.Json.Schema.Utils;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Pool;

namespace Saesentsessis.Editor.Json.Schema
{
	[BurstCompile]
	[ScriptedImporter(2, "uvjsonschema")]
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
						   continue;
					   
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
			
			// Appending 8 bytes of margin at the end of the stream to mitigate possibility of AccessViolationException
			// if any of the parsing logic would read 8 byte block past the stream length.
			using var dataBuffer = new NativeArray<byte>((int)stream.Length + TrailingByteOffset, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
			ClearTrailingBytes(dataBuffer, TrailingByteOffset);

			var length = ReadTillTheEnd(stream, dataBuffer);

			var referenceRanges = new UnsafeList<RangeInt>(16, Allocator.Temp);
			var anchorRanges = new UnsafeList<RangeInt>(16, Allocator.Temp);

			try
			{
				JsonUtils.ExtractTags(dataBuffer.GetSubArray(0, length), ref referenceRanges, ref anchorRanges);
				RemoveCircularDependencies(dataBuffer, ref anchorRanges, ref referenceRanges);

				var names = new HashSet<string>(referenceRanges.Length * 2);

				foreach (var range in referenceRanges)
					names.Add(Encoding.UTF8.GetString(dataBuffer.AsReadOnlySpan().Slice(range.start, range.length)));

				SyncDependencies(references, names);
			}
			catch (Exception ex)
			{
				referenceRanges.Dispose();
				anchorRanges.Dispose();
				
				ctx.LogImportError(ex.Message, ctx.mainObject);
				return;
			}

			if (HasUnresolvedDependencies(references, ctx))
			{
				referenceRanges.Dispose();
				anchorRanges.Dispose();
				
				ctx.LogImportWarning("Found unresolved dependencies. Assign them to finish importing.", ctx.mainObject);
				ctx.SetMainObject(null);
				return;
			}

			var importContext = new NativeJsonSchema.ImportContext(32, 256, Allocator.TempJob);
			var guidHashToLocalIdMap = new NativeHashMap<int, int>(256, Allocator.Temp);
			
			var guidStr = AssetDatabase.AssetPathToGUID(ctx.assetPath);
			var guidHash = StringUtils.CalculateFNV1aHash(guidStr.AsSpan());

			var rootLocalId = --importContext.LastUnresolvedId.Value;
			guidHashToLocalIdMap.Add(guidHash, rootLocalId);

			SymbolsContext symbolsContext = default;
			
			if (produceSymbolsAsset)
				symbolsContext = new SymbolsContext(128, 16, Allocator.Temp);
			
			try
			{
				if (PopulateReferenceData(ctx, references, guidHashToLocalIdMap, ref importContext, produceSymbolsAsset, ref symbolsContext) == false)
					return;
				
				if (produceSymbolsAsset)
				{
					var rootAnchorRanges = new UnsafeList<RangeInt>(16, Allocator.Temp);
					var rootReferenceRanges = new UnsafeList<RangeInt>(16, Allocator.Temp);
					var rootPropertyRanges = new UnsafeList<RangeInt>(16, Allocator.Temp);

					JsonUtils.ExtractTags(dataBuffer.GetSubArray(0, length), ref rootReferenceRanges, ref rootAnchorRanges);
					JsonUtils.ExtractProperties(dataBuffer.GetSubArray(0, length), ref rootPropertyRanges);

					AppendToSymbolsContext(dataBuffer, ref rootAnchorRanges, ref symbolsContext);
					AppendToSymbolsContext(dataBuffer, ref rootPropertyRanges, ref symbolsContext);

					rootAnchorRanges.Dispose();
					rootReferenceRanges.Dispose();
					rootPropertyRanges.Dispose();
				}

				NativeJsonSchema.Traverse(dataBuffer, ref importContext);

				if (LogErrorIfRequired(ctx, dataBuffer, importContext.OperationResult.Value))
					return;
				
				var rootNodeIndex = importContext.Nodes.Length - 1;
				importContext.LocalIdToNodeIndexMap.Add(rootLocalId, rootNodeIndex);

				if (ResolveDependencies(ctx, ref importContext) == false)
					return;
				
				var schema = new NativeJsonSchema(importContext.Nodes.AsArray(), importContext.Properties.AsArray());

				var instance = ScriptableObject.CreateInstance<JsonSchemaDataBlob>();
				instance.name = Path.GetFileNameWithoutExtension(ctx.assetPath);
				
				PushDataBlob(ref schema, instance);
				ctx.AddObjectToAsset("MainAsset", instance);
				ctx.SetMainObject(instance);

				if (produceSymbolsAsset == false || symbolsContext.Text.IsEmpty)
					return;

				var symbolsInstance = ScriptableObject.CreateInstance<JsonSchemaSymbolsDataBlob>();
				symbolsInstance.name = $"{instance.name} Symbols";

				PushDataBlob(ref symbolsContext.Text, ref symbolsContext.Ranges, symbolsInstance);

				ctx.AddObjectToAsset("SymbolsAsset", symbolsInstance);
			}
			finally
			{
				symbolsContext.Dispose();
				
				referenceRanges.Dispose();
				anchorRanges.Dispose();
				
				guidHashToLocalIdMap.Dispose();
				importContext.Dispose();
			}
		}

		private static unsafe bool PopulateReferenceData(
			AssetImportContext context,
			IReadOnlyList<EditorSchemaDependency> references,
			NativeHashMap<int, int> guidHashToLocalIdMap,
			ref NativeJsonSchema.ImportContext importContext,
			bool extractSymbols,
			ref SymbolsContext symbolsContext)
		{
			var result = true;
			StringBuilder builder = null;

			foreach (var reference in references)
			{
				if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(reference.target, out var guidString, out _) == false)
					continue;

				if (GUID.TryParse(guidString, out var guid) == false || guid == default)
					return false;
				
				var guidHash = StringUtils.CalculateFNV1aHash(guidString.AsSpan());
				var anchorHash = StringUtils.CalculateFNV1aHash(reference.alias.AsSpan());
				
				if (guidHashToLocalIdMap.TryGetValue(guidHash, out var localId))
				{
					if (importContext.AnchorHashToNodeIndexMap.TryAdd(anchorHash, localId) == false)
					{
						builder ??= new StringBuilder();
						builder.Length = 0;

						builder.Append('[').Append(Path.GetFileNameWithoutExtension(context.assetPath)).Append('.')
							.Append(reference.alias).Append(']').Append(' ');

						builder.Append("Found duplicate dependency name: \"")
							.Append(reference.alias).Append("\".");
						
						context.LogImportError(builder.ToString());
					}
					
					continue;
				}

				var assetPath = AssetDatabase.GUIDToAssetPath(guid);

				var typelessImporter = GetAtPath(assetPath);
				
				if (typelessImporter == null)
					return false;
				
				var nestedImporter = typelessImporter as JsonSchemaImporter;

				// ToDo: add support for import of json schema assets
				if (nestedImporter == null)
					return false;

				var nextLocalId = --importContext.LastUnresolvedId.Value;
				guidHashToLocalIdMap.Add(guidHash, nextLocalId);

				if (PopulateReferenceData(context, nestedImporter.references, guidHashToLocalIdMap, ref importContext, extractSymbols, ref symbolsContext) == false)
					result = false;
				
				using var stream = File.Open(assetPath, FileMode.Open, FileAccess.Read, FileShare.Read);
				using var dataBuffer = new NativeArray<byte>((int)stream.Length + TrailingByteOffset, Allocator.Temp,
					NativeArrayOptions.UninitializedMemory);
				ClearTrailingBytes(dataBuffer, TrailingByteOffset);
				
				var length = ReadTillTheEnd(stream, dataBuffer);
				var subDataBuffer = dataBuffer.GetSubArray(0, length);
				
				if (extractSymbols)
				{
					var anchorRanges = new UnsafeList<RangeInt>(32, Allocator.Temp);
					var referenceRanges = new UnsafeList<RangeInt>(32, Allocator.Temp);
					var propertyRanges = new UnsafeList<RangeInt>(32, Allocator.Temp);

					JsonUtils.ExtractTags(subDataBuffer, ref referenceRanges, ref anchorRanges);
					JsonUtils.ExtractProperties(subDataBuffer, ref propertyRanges);

					AppendToSymbolsContext(dataBuffer, ref anchorRanges, ref symbolsContext);
					AppendToSymbolsContext(dataBuffer, ref propertyRanges, ref symbolsContext);

					anchorRanges.Dispose();
					referenceRanges.Dispose();
					propertyRanges.Dispose();
				}
				
				NativeJsonSchema.Traverse(subDataBuffer, ref importContext);

				var rootNodeIndex = importContext.Nodes.Length - 1;

				importContext.LocalIdToNodeIndexMap.Add(nextLocalId, rootNodeIndex);
				importContext.AnchorHashToNodeIndexMap.Add(anchorHash, rootNodeIndex);

				if (importContext.OperationResult.Value.ErrorCode == JsonOperationError.None)
					continue;
				
				builder ??= new StringBuilder();
				builder.Length = 0;

				builder.Append('[').Append(Path.GetFileNameWithoutExtension(assetPath)).Append('.')
					.Append(reference.alias).Append(']').Append(' ');
				
				var fixedString = importContext.OperationResult.Value.ToFixedString((byte*)dataBuffer.GetUnsafeReadOnlyPtr(), length);

				builder.Append(fixedString.ConvertToString());
				
				context.LogImportError(builder.ToString(), nestedImporter);
				importContext.OperationResult.Value = default;
				result = false;
			}

			return result;
		}
		
		[BurstCompile(DisableSafetyChecks = true)]
		private static unsafe void AppendToSymbolsContext(
			in NativeArray<byte> buffer,
			ref UnsafeList<RangeInt> extractedRanges,
			ref SymbolsContext ctx)
		{
			var dataPtr = (byte*)buffer.GetUnsafeReadOnlyPtr();

			var rangePtr = extractedRanges.Ptr;
			var rangeEndPtr = rangePtr + extractedRanges.Length;
			
			var textPtr = ctx.Text.GetUnsafePtr();
			
			while (rangeEndPtr > rangePtr)
			{
				ref readonly var range = ref *rangePtr++;
				var span = new ReadOnlySpan<byte>(dataPtr + range.start, range.length);
				var hash = StringUtils.CalculateFNV1aHash(span);
				
				if (ctx.RangeHashes.Add(hash) == false)
					continue;

				var textLength = ctx.Text.Length;
				
				if (ctx.Text.Capacity < textLength + range.length)
					ctx.Text.Capacity = math.max(ctx.Text.Capacity * 2, textLength + range.length);

				UnsafeUtility.MemCpy(textPtr + textLength, dataPtr + range.start, range.length);
				ctx.Text.Length += range.length;

				ctx.Ranges.Add(new RangeInt(textLength, range.length));
			}
		}

		private static unsafe bool ResolveDependencies(AssetImportContext ctx, ref NativeJsonSchema.ImportContext context)
		{
			var propertiesPtr = context.Properties.GetUnsafePtr();
			var propertiesEndPtr = propertiesPtr + context.Properties.Length;

			while (propertiesEndPtr > propertiesPtr)
			{
				ref var property = ref *propertiesPtr++;
				
				if (property.NodeIndex >= 0)
					continue;

				if (context.LocalIdToNodeIndexMap.TryGetValue(property.NodeIndex, out var resolvedNodeIndex))
				{
					property = new RuntimeJsonSchemaProperty(property.GetHashCode(), resolvedNodeIndex);
					continue;
				}

				ctx.LogImportError("Found unresolved reference in object properties. Check typos in #ref() declarations.");
				return false;
			}

			var nodesPtr = context.Nodes.GetUnsafePtr();
			var nodesEndPtr = nodesPtr + context.Nodes.Length;

			while (nodesEndPtr > nodesPtr)
			{
				ref var node = ref *nodesPtr++;
				
				if (node.Type != JsonSchemaType.Array || node.ArrayElementSchemaIndex >= 0)
					continue;

				if (context.LocalIdToNodeIndexMap.TryGetValue(node.ArrayElementSchemaIndex, out var resolvedNodeIndex))
				{
					node = RuntimeJsonSchemaNode.CreateArray(resolvedNodeIndex, node.EnforceUniqueElements);
					continue;
				}
				
				ctx.LogImportError("Found unresolved reference in array bounds. Check typos in #ref() declarations.");
				return false;
			}

			return true;
		}
		
		private static unsafe void PushDataBlob(ref NativeJsonSchema schema, JsonSchemaDataBlob blob)
		{	
			var nodesByteSize = (long)schema.Nodes.Length * UnsafeUtility.SizeOf<RuntimeJsonSchemaNode>();
			var propertiesByteSize = (long)schema.Properties.Length * UnsafeUtility.SizeOf<RuntimeJsonSchemaProperty>();
			
			var data = new byte[8 + nodesByteSize + propertiesByteSize];
			
			fixed (byte* dataPtr = data)
			{
				*(int*)dataPtr = schema.Nodes.Length;
				var currentPtr = dataPtr + sizeof(int);
				*(int*)currentPtr = schema.Properties.Length;
				currentPtr += sizeof(int);

				if (nodesByteSize > 0)
				{
					UnsafeUtility.MemCpy(currentPtr, schema.Nodes.GetUnsafeReadOnlyPtr(), nodesByteSize);
					currentPtr += nodesByteSize;
				}

				if (propertiesByteSize > 0)
					UnsafeUtility.MemCpy(currentPtr, schema.Properties.GetUnsafeReadOnlyPtr(), propertiesByteSize);
			}
			
			blob.InjectData(data);
			schema.Dispose();
		}

		private static unsafe void PushDataBlob(
			ref UnsafeText text, ref UnsafeList<RangeInt> nameRanges, JsonSchemaSymbolsDataBlob blob)
		{
			var array = NativeArrayUnsafeUtility.ConvertExistingDataToNativeArray<byte>(text.GetUnsafePtr(),
				text.Length, Allocator.None);
			
			var nameRangesByteSize = (long)nameRanges.Length * UnsafeUtility.SizeOf<RangeInt>();
			
			// ToDo: on .NET 5+, we can allocate GC block without zeroing it out with GC.AllocateUninitializedArray<T>(length)
			var data = new byte[8L + nameRangesByteSize + array.Length];

			fixed (byte* dataPtr = data)
			{
				*(int*)dataPtr = nameRanges.Length;
				var currentPtr = dataPtr + sizeof(int) * 2;
				
				if (nameRangesByteSize > 0)
					UnsafeUtility.MemCpy(currentPtr, nameRanges.Ptr, nameRangesByteSize);
				
				currentPtr += nameRangesByteSize;
				
				if (array.Length > 0)
					UnsafeUtility.MemCpy(currentPtr, text.GetUnsafePtr(), array.Length);
			}
			
			blob.InjectData(data);
		}
		
		[BurstCompile(DisableSafetyChecks = true)]
		private static void RemoveCircularDependencies(
			[ReadOnly, NoAlias] in NativeArray<byte> dataBuffer,
			[ReadOnly, NoAlias] ref UnsafeList<RangeInt> anchorRanges,
			[NoAlias] ref UnsafeList<RangeInt> referenceRanges)
		{
			using var anchorSet = new UnsafeHashSet<int>(anchorRanges.Length, Allocator.Temp);

			foreach (var range in anchorRanges)
				anchorSet.Add(StringUtils.CalculateFNV1aHash(dataBuffer.AsReadOnlySpan().Slice(range.start, range.length)));

			for (var i = referenceRanges.Length - 1; i >= 0; i--)
			{
				var hash = StringUtils.CalculateFNV1aHash(dataBuffer.AsReadOnlySpan().Slice(referenceRanges[i].start, referenceRanges[i].length));
					
				if (anchorSet.Contains(hash) == false)
					continue;
					
				referenceRanges.RemoveAtSwapBack(i);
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

		private static unsafe bool LogErrorIfRequired(AssetImportContext ctx, NativeArray<byte> dataBuffer, JsonOperationResult result)
		{
			if (result.ErrorCode == JsonOperationError.None)
				return false;
			
			var builder = new StringBuilder();

			builder.Append('[').Append(Path.GetFileNameWithoutExtension(ctx.assetPath)).Append(']').Append(' ');
			
			var fixedString = result.ToFixedString((byte*)dataBuffer.GetUnsafeReadOnlyPtr(), dataBuffer.Length);

			builder.Append(fixedString.ConvertToString());
			
			ctx.LogImportError(builder.ToString());

			return true;
		}
		
		private struct SymbolsContext : IDisposable
		{
			public UnsafeText Text;
			public UnsafeList<RangeInt> Ranges;
			public UnsafeHashSet<int> RangeHashes;

			public SymbolsContext(int textCapacity, int rangesCapacity, Allocator allocator)
			{
				Text = new UnsafeText(textCapacity, allocator);
				Ranges = new UnsafeList<RangeInt>(rangesCapacity, allocator);
				RangeHashes = new UnsafeHashSet<int>(rangesCapacity, allocator);
			}

			public void Dispose()
			{
				Text.Dispose();
				Ranges.Dispose();
				RangeHashes.Dispose();
			}
		}
	}
}