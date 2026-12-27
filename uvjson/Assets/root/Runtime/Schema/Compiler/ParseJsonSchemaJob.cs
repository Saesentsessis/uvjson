using System;
using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using Saesentsessis.Json.Schema.Validation.Core;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Saesentsessis.Json.Schema.Validation.Core.Duplicates;
using Saesentsessis.Json.Schema.Validation.Core.Validators;
using Unity.Burst;
using Unity.Burst.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
#if UNITY_6000_0_OR_NEWER == false
using EntityId = System.Int32;
#endif

namespace Saesentsessis.Json.Schema.Compiler
{
	// ToDo: refactor this job from recursive parser to a stack based one.
	[BurstCompile(DisableSafetyChecks = true)]
	internal unsafe partial struct ParseJsonSchemaJob : IJob
	{
		#region Constants
		
		private const int ScopeDepthLimit = 64;

		// Names around each other. They nest without brackets, and each takes stack
		private const int AnchorDepthLimit = 128;

		/// <summary>
		/// <see cref="RuntimeJsonSchemaNode.UniquePropertyIndex"/> without a key. Below it, until the references are resolved:
		/// this minus 1 minus the key's offset in <see cref="Keys"/>.
		/// </summary>
		private const int NoUniqueKey = -1;

		const ulong SevenSymbolMask = 0x00FFFFFFFFFFFFFF;
		const ulong SixSymbolMask = 0x0000FFFFFFFFFFFF;
		const ulong FiveSymbolMask = 0x000000FFFFFFFFFF;
		const uint ThreeSymbolMask = 0x00FFFFFF;
			
		// 'a'(0x61), 'n'(0x6E), 'c'(0x63), 'h'(0x68), 'o'(0x6F), 'r'(0x72), '('(0x28)
		const ulong AnchorMagic = 0x0028726F68636E61;
		// 'a'(0x61), 'n'(0x6E), 'y'(0x79)
		const uint AnyMagic = 0x00796E61;
		// 'b'(0x62), 'o'(0x6F), 'o'(0x6F), 'l'(0x6C)
		const uint BoolMagic = 0x6C6F6F62;
		// 'd'(0x64), 'e'(0x65), 'c'(0x63), 'i'(0x69), 'm'(0x6D), 'a'(0x61), 'l'(0x6C),
		const ulong DecimalMagic = 0x006C616D69636564;
		// 'f'(0x66), 'l'(0x6C), 'e'(0x65), 'x'(0x78), 'i'(0x69), 'b'(0x62), 'l'(0x6C), 'e'(0x65)
		const ulong FlexibleMagic = 0x656C626978656C66;
		// 'n'(0x6E), 'u'(0x75), 'l'(0x6C), 'l'(0x6C)
		const uint NullMagic = 0x6C6C756E;
		// 'n'(0x6E), 'u'(0x75), 'l'(0x6C), 'l'(0x6C), 'a'(0x61), 'b'(0x62), 'l'(0x6C), 'e'(0x65)
		const ulong NullableMagic = 0x656C62616C6C756E;
		// 'n'(0x6E), 'u'(0x75), 'm'(0x6D), 'b'(0x62), 'e'(0x65), 'r'(0x72)
		const ulong NumberMagic = 0x00007265626D756E;
		// 'o'(0x6F), 'p'(0x70), 't'(0x74), 'i'(0x69), 'o'(0x6F), 'n'(0x6E), 'a'(0x61), 'l'(0x6C)
		const ulong OptionalMagic = 0x6C616E6F6974706F;
		// 'r'(0x72), 'e'(0x65), 'f'(0x66), '('(0x28)
		const uint RefMagic = 0x28666572;
		// 's'(0x73), 't'(0x74), 'r'(0x72), 'i'(0x69), 'n'(0x6E), 'g'(0x67)
		const ulong StringMagic = 0x0000676E69727473;
		// 'u'(0x75), 'n'(0x6E), 'i'(0x69), 'q'(0x71), 'u'(0x75), 'e'(0x65)
		const ulong UniqueMagic = 0x0000657571696E75;
		
		// 'm'(0x6D), 'i'(0x69), 'n'(0x6E), ':'(0x3A)
		const uint MinMagic = 0x3A6E696D;
		// 'm'(0x6D), 'a'(0x61), 'x'(0x78), ':'(0x3A)
		const uint MaxMagic = 0x3A78616D;
		
		// 'e'(0x65), 'm'(0x6D), 'p'(0x70), 't'(0x74), 'y'(0x79), ':'(0x3A)
		const ulong EmptyMagic = 0x00003A7974706D65;
		// 't'(0x74), 'r'(0x72), 'u'(0x75), 'e'(0x65) stored as Little-Endian ulong
		const uint TrueMagic = 0x65757274;
		// 'f'(0x66), 'a'(0x61), 'l'(0x6C), 's'(0x73) stored as Little-Endian ulong
		const ulong FalseMagic = 0x00000065736C6166;
		
		#endregion
		
		[NativeDisableUnsafePtrRestriction]
		[ReadOnly] public byte* DataPtr;
		[ReadOnly] public int Length;
		[WriteOnly] public NativeReference<JsonOperationResult> Result;

		public NativeList<RuntimeJsonSchemaNode> Nodes;
		public NativeList<RuntimeJsonSchemaProperty> Properties;
		public NativeList<byte> Keys;

		/// <summary>The text of the names in <see cref="SchemaCompilerTables.Names"/>.</summary>
		public NativeList<byte> Names;

		[NativeDisableUnsafePtrRestriction]
		internal SchemaCompilerTables* Tables;

		public NativeHashMap<FNV1aHash, int> ObjectHashToNodeIndexMap;

		// Node index and the '#' of the #unique arrays added here: what they compare can only be checked at the end
		private UnsafeList<int2> _uniqueArrays;

		// Of each node, one more than the '#' of the last #unique array that is this node, or 0
		private UnsafeList<int> _uniqueStarts;

		// The local id of each nullable copy of a node that wasn't known yet, and what it is a copy of
		private UnsafeList<int2> _nullableCopies;

		// Those of all objects being compiled, the innermost one's last
		private UnsafeList<DeclaredProperty> _declared;

		// Methods that move it often work on a copy, which stays in a register
		private int _index;
		private int _depth;
		private int _anchorDepth;

		// Which limits of the #number being compiled only fit in a ulong. Reset by whoever reads it
		private JsonNumberOptions _unsignedLimits;
		
		/// <summary>Compiles the text on this thread.</summary>
		public static void Run(ref ParseJsonSchemaJob job)
		{
			fixed (ParseJsonSchemaJob* jobPtr = &job)
				Run(jobPtr);
		}

		// Not through IJob.Run, which only the main thread can call
		[BurstCompile(DisableSafetyChecks = true)]
		private static void Run(ParseJsonSchemaJob* job) => job->Execute();

		public void Execute()
		{
			var firstLocalId = Tables->LocalIds.Length;

			// Not Allocator.Temp, which only the main thread and jobs have
			_uniqueArrays = new UnsafeList<int2>(4, Allocator.TempJob);
			_uniqueStarts = new UnsafeList<int>(0, Allocator.TempJob);
			_nullableCopies = new UnsafeList<int2>(0, Allocator.TempJob);
			_declared = new UnsafeList<DeclaredProperty>(64, Allocator.TempJob);

			if (ParseNode(out var rootIndex, false) && ParseEnd() && ResolveNullableCopies(firstLocalId) && ResolveReferences() && ResolveUniqueArrays() &&
			    ResolveNodeIndex(rootIndex, out rootIndex))
				PlaceRootLast(rootIndex);
			else
				JsonErrorToken<Utf8CodeUnits>.Locate(DataPtr, Length, Result.GetUnsafePtrWithoutChecks(), true);

			_uniqueArrays.Dispose();
			_uniqueStarts.Dispose();
			_nullableCopies.Dispose();
			_declared.Dispose();
		}

		private bool ParseEnd()
		{
			SkipWhitespaces();

			if (_index >= Length)
				return true;

			JsonOperationResult.TrailingGarbage(_index, out *Result.GetUnsafePtrWithoutChecks());
			return false;
		}

		// Everything that reads a compiled schema takes its last node as the root. The parsed root can be an earlier
		// one: a reference, or a node equal to one that a referenced schema already added
		private void PlaceRootLast(int rootIndex)
		{
			if (rootIndex == Nodes.Length - 1)
				return;

			var root = Nodes[rootIndex];
			Nodes.Add(root);
		}

		// Nullable twice is the same as once, so each one is first followed to a node that isn't one of these copies
		private bool ResolveNullableCopies(int firstLocalId)
		{
			if (_nullableCopies.Length == 0)
				return true;

			for (var i = 0; i < _nullableCopies.Length; i++)
			{
				ref var copy = ref _nullableCopies.ElementAt(i);

				if (ResolveNodeIndex(copy.x, out copy.y) == false)
					return false;
			}

			// What was resolved so far went past the copies
			for (var i = firstLocalId; i < Tables->LocalIds.Length; i++)
				Tables->LocalIds.Ptr[i].Resolved = NativeJsonSchema.InvalidNodeIndex;

			foreach (var copy in _nullableCopies)
				Tables->LocalIds.Ptr[~copy.x].Target = GetOrAddNullable(copy.y);

			return true;
		}

		// The same node, but null is accepted too. The node itself stays: others can refer to it
		private int GetOrAddNullable(int nodeIndex)
		{
			if (nodeIndex < 0)
			{
				var localId = Tables->AddLocalId(nodeIndex, -1);
				_nullableCopies.Add(new int2(localId, nodeIndex));
				return localId;
			}

			var node = Nodes[nodeIndex];

			if (node.IsNullable || node.Type == JsonSchemaType.Any)
				return nodeIndex;

			var copyIndex = GetOrAddNode(node.WithNullable(true));

			// An array that still has to be checked, so the copy has to be too
			if (UniqueStartOf(nodeIndex) != 0 && UniqueStartOf(copyIndex) == 0)
				AddUniqueArray(copyIndex, UniqueStartOf(nodeIndex) - 1);

			return copyIndex;
		}

		private int UniqueStartOf(int nodeIndex) => nodeIndex < _uniqueStarts.Length ? _uniqueStarts.Ptr[nodeIndex] : 0;

		/// <param name="start">Of the declaration, for an error.</param>
		private void AddUniqueArray(int nodeIndex, int start)
		{
			if (nodeIndex >= _uniqueStarts.Length)
				_uniqueStarts.Resize(Nodes.Length, NativeArrayOptions.ClearMemory);

			_uniqueStarts.Ptr[nodeIndex] = start + 1;
			_uniqueArrays.Add(new int2(nodeIndex, start));
		}

		private bool ResolveReferences()
		{
			var propertiesPtr = Properties.GetUnsafePtr();
			
			for (var propertyIndex = Properties.Length - 1; propertyIndex >= 0; propertyIndex--)
			{
				ref var property = ref propertiesPtr[propertyIndex];
				
				if (property.NodeIndex >= 0)
					continue;

				if (ResolveNodeIndex(property.NodeIndex, out var resolvedNodeIndex) == false)
					return false;
				
				property = property.WithNodeIndex(resolvedNodeIndex);
			}

			var nodesPtr = Nodes.GetUnsafePtr();
			
			for (var nodeIndex = Nodes.Length - 1; nodeIndex >= 0; nodeIndex--)
			{
				ref var node = ref nodesPtr[nodeIndex];
				
				if (node.Type != JsonSchemaType.Array || node.ArrayElementSchemaIndex >= 0)
					continue;

				if (ResolveNodeIndex(node.ArrayElementSchemaIndex, out var resolvedNodeIndex) == false)
					return false;

				node = RuntimeJsonSchemaNode.CreateArray(resolvedNodeIndex, node.EnforceUniqueElements,
					node.UniquePropertyIndex).WithNullable(node.IsNullable);
			}

			return true;
		}

		// The key of a #unique(key) array becomes the index of the element's property
		private bool ResolveUniqueArrays()
		{
			foreach (var array in _uniqueArrays)
			{
				ref var node = ref Nodes.ElementAt(array.x);
				ref var element = ref Nodes.ElementAt(node.ArrayElementSchemaIndex);

				// Without a key, or an equal array has been resolved already
				if (node.UniquePropertyIndex >= NoUniqueKey)
				{
					if (node.UniquePropertyIndex >= 0 || element.Type is JsonSchemaType.String or JsonSchemaType.Number or JsonSchemaType.Boolean)
						continue;
				}
				else if (element.Type == JsonSchemaType.Object)
				{
					var index = FindUniqueProperty(element, NoUniqueKey - 1 - node.UniquePropertyIndex);

					if (index >= 0)
					{
						node = RuntimeJsonSchemaNode.CreateArray(node.ArrayElementSchemaIndex, true, index).WithNullable(node.IsNullable);
						continue;
					}
				}

				JsonOperationResult.InvalidUniqueDeclaration(array.y, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			return true;
		}

		// Among the properties of the object, or -1 if it isn't there or no number or string. Equal offsets mean the same key
		private int FindUniqueProperty(in RuntimeJsonSchemaNode element, int keyOffset)
		{
			for (var i = element.RequiredPropertiesCount + element.OptionalPropertiesCount - 1; i >= 0; i--)
			{
				var property = Properties[element.PropertiesStartIndex + i];

				if (property.KeyOffset == keyOffset)
					return Nodes[property.NodeIndex].Type is JsonSchemaType.Number or JsonSchemaType.String ? i : -1;
			}

			return -1;
		}

		// Follows local ids (negative) to a node. An anchor can hold just another reference, so one step may not be
		// enough, and references that only lead to each other never reach a node: that's an error, because the
		// validators take a negative index as "any value"
		private bool ResolveNodeIndex(int index, out int nodeIndex)
		{
			const int invalid = NativeJsonSchema.InvalidNodeIndex;

			var ids = Tables->LocalIds.Ptr;
			var name = -1;
			nodeIndex = index;

			// Each local id is visited at most once unless they form a cycle
			for (var steps = Tables->LocalIds.Length; nodeIndex < 0 && steps >= 0; steps--)
			{
				ref readonly var id = ref ids[~nodeIndex];
				var next = id.Resolved != invalid ? id.Resolved : id.Target;

				if (next == invalid)
				{
					if (id.Name < 0)
						break;

					// For the error: an id in the middle of a cycle can be one without a name
					name = id.Name;
					next = Tables->Names.NodeOf(name);

					if (next == invalid)
						break;
				}

				nodeIndex = next;
			}

			if (nodeIndex < 0)
			{
				var range = name < 0 ? default : new RangeInt(Tables->Names.ReferenceStartOf(name), Tables->Names.LengthOf(name));
				JsonOperationResult.FoundUnresolvedReference(range.start, range.length, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			while (index < 0 && ids[~index].Resolved == invalid)
			{
				ref var id = ref ids[~index];
				id.Resolved = nodeIndex;
				index = id.Target != invalid ? id.Target : Tables->Names.NodeOf(id.Name);
			}

			return true;
		}

		/// <param name="isNullable">After <c>#nullable</c>.</param>
		private bool ParseNode(out int index, bool isNullable)
		{
			SkipWhitespaces();

			if (_index >= Length)
			{
				index = NativeJsonSchema.InvalidNodeIndex;
				JsonOperationResult.UnexpectedEndWhileParsingValue(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			switch (DataPtr[_index])
			{
				case (byte)'{':
					return ParseObject(out index, false, isNullable);
				case (byte)'[':
					return ParseArray(out index, -1, NoUniqueKey, isNullable);
				case (byte)'#':
					return ParseDeclaration(out index, isNullable);
				default:
					index = NativeJsonSchema.InvalidNodeIndex;
					JsonOperationResult.InvalidDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
			}
		}

		private bool ParseDeclaration(out int index, bool isNullable)
		{
			index = NativeJsonSchema.InvalidNodeIndex;
			
			// Consume hash symbol
			_index++;
			
			// The shortest one is '#any'
			if (_index + 3 > Length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}
			
			var c = LoadChunk();
			
			switch ((byte)c)
			{
				case 0x61: // 'a'
					if ((c & SevenSymbolMask) == AnchorMagic)
					{
						_index += 7;
						return ParseAnchorDeclaration(out index, isNullable);
					}

					if (((uint)c & ThreeSymbolMask) == AnyMagic)
					{
						// Null is one of its values
						if (isNullable)
							return InvalidNullable();

						_index += 3;
						index = GetOrAddNode(RuntimeJsonSchemaNode.Any);
						return true;
					}
					break;

				case 0x62: // 'b'
					if ((uint)c == BoolMagic)
					{
						_index += 4;
						index = GetOrAddNode(RuntimeJsonSchemaNode.Boolean.WithNullable(isNullable));
						return true;
					}
					break;

				case 0x64: // 'd'
					if ((c & SevenSymbolMask) == DecimalMagic)
					{
						_index += 7;
						return ParseDecimalDeclaration(out index, isNullable);
					}
					break;
				
				case 0x66: // 'f'
					if (c == FlexibleMagic)
					{
						_index += 8;
						SkipWhitespaces();

						if (_index < Length && DataPtr[_index] == '{')
							return ParseObject(out index, true, isNullable);
						
						JsonOperationResult.ValueIsNotAnObject(_index, out *Result.GetUnsafePtrWithoutChecks());
						return false;
					}
					break;

				case 0x6E: // 'n'
					if ((c & SixSymbolMask) == NumberMagic)
					{
						_index += 6;
						return ParseNumberDeclaration(out index, isNullable);
					}

					if (c == NullableMagic && isNullable == false)
					{
						_index += 8;
						return ParseNode(out index, true);
					}

					// Twice, or '#null', which is easily mistaken for it
					if ((uint)c == NullMagic)
						return InvalidNullable();
					break;

				case 0x72: // 'r'
					if ((uint)c == RefMagic)
					{
						_index += 4;
						return ParseReferenceDeclaration(out index, isNullable);
					}
					break;

				case 0x73: // 's'
					if ((c & SixSymbolMask) == StringMagic)
					{
						_index += 6;
						return ParseStringDeclaration(out index, isNullable);
					}
					break;

				case 0x75: // 'u'
					if ((c & SixSymbolMask) == UniqueMagic)
					{
						_index += 6;
						return ParseUniqueDeclaration(out index, isNullable);
					}
					break;
			}

			// Unrecognized declaration
			JsonOperationResult.InvalidDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
			return false;
		}

		// At the '#' before the index
		private bool InvalidNullable()
		{
			JsonOperationResult.InvalidNullableDeclaration(_index - 1, out *Result.GetUnsafePtrWithoutChecks());
			return false;
		}
		
		private struct DeclaredProperty
		{
			public RuntimeJsonSchemaProperty Property;
			public int Key;
			public int PreviousOwner;
			public bool IsOptional;
		}

		private bool ParseObject(out int nodeIndex, bool flexible, bool isNullable)
		{
			nodeIndex = NativeJsonSchema.InvalidNodeIndex;

			if (_depth + 1 >= ScopeDepthLimit)
			{
				JsonOperationResult.ScopeDepthLimitExceeded(_index, ScopeDepthLimit, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			// Consume opening bracket
			_index++;
			SkipWhitespaces();

			if (_index >= Length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingObject(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			// Empty object is valid declaration
			if (DataPtr[_index] == (byte)'}')
			{
				_index++;
				nodeIndex = GetOrAddNode(RuntimeJsonSchemaNode.CreateObject(0, 0, 0, flexible).WithNullable(isNullable));
				return true;
			}

			var firstDeclared = _declared.Length;

			_depth++;
			var isParsed = ParseProperties(Tables->NextObject());
			_depth--;

			// After a failure too: the tables are used for other files
			for (var i = firstDeclared; i < _declared.Length; i++)
				Tables->SetKeyOwner(_declared.Ptr[i].Key, _declared.Ptr[i].PreviousOwner);

			if (isParsed)
				nodeIndex = GetOrAddObject(_declared.Ptr + firstDeclared, _declared.Length - firstDeclared, flexible, isNullable);

			_declared.Length = firstDeclared;
			return isParsed;
		}

		// From the first key up to and including the closing bracket
		private bool ParseProperties(int objectId)
		{
			var data = DataPtr;
			var length = Length;
			var index = _index;

			while (true)
			{
				index = SkipWhitespaces(data, length, index);

				if (index >= length)
					break;

				var isOptional = data[index] == (byte)'#';

				if (isOptional)
				{
					index++;

					if (index + 8 > length || *(ulong*)(data + index) != OptionalMagic)
					{
						JsonOperationResult.InvalidOptionalDeclaration(index, out *Result.GetUnsafePtrWithoutChecks());
						return false;
					}

					index = SkipWhitespaces(data, length, index + 8);
				}

				if (ExtractKey(data, length, ref index, out var range, out var isPlain) == false ||
				    DeclareKey(data, range, isPlain, isOptional, objectId) == false)
					return false;

				var declared = _declared.Length - 1;

				index = SkipWhitespaces(data, length, index);

				if (index >= length || data[index] != (byte)':')
				{
					JsonOperationResult.ExpectedColon(index, index < length ? (char)data[index] : '\0', out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				// Consume ':'
				_index = index + 1;

				if (ParseNode(out var propertyNodeIndex, false) == false)
					return false;

				ref var property = ref _declared.Ptr[declared].Property;
				property = property.WithNodeIndex(propertyNodeIndex);

				index = SkipWhitespaces(data, length, _index);

				if (index >= length)
					break;

				if (data[index] == (byte)',')
				{
					index++;
					continue;
				}

				if (data[index] == (byte)'}')
				{
					_index = index + 1;
					return true;
				}

				JsonOperationResult.InvalidObjectContinuation(index, (char)data[index], out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			JsonOperationResult.UnexpectedEndWhileParsingObject(index, out *Result.GetUnsafePtrWithoutChecks());
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private bool DeclareKey(byte* data, RangeInt range, bool isPlain, bool isOptional, int objectId)
		{
			var key = GetOrAddKey(data + range.start, range.length, isPlain);
			var owner = Tables->SetKeyOwner(key, objectId);

			if (Hint.Unlikely(owner == objectId))
			{
				// At the opening quote, as for a duplicate key in a document
				JsonOperationResult.DuplicatePropertyDeclaration(range.start - 1, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			_declared.Add(new DeclaredProperty
			{
				Property = Tables->Keys[key],
				Key = key,
				PreviousOwner = owner,
				IsOptional = isOptional
			});

			return true;
		}

		// Objects with the same keys and values share a node, whatever the order of their keys. The properties themselves
		// stay in declaration order (required ones first): documents usually list keys in that order, and the two-stage
		// validator tries the property after the last one matched before searching
		private int GetOrAddObject(DeclaredProperty* declared, int count, bool flexible, bool isNullable)
		{
			var requiredSum = 0ul;
			var optionalSum = 0ul;
			var optionalCount = 0;

			// A sum doesn't depend on the order
			for (var i = 0; i < count; i++)
			{
				var mixed = Mix((ulong)(uint)declared[i].Property.KeyOffset << 32 | (uint)declared[i].Property.NodeIndex);
				var isOptional = declared[i].IsOptional;

				requiredSum += isOptional ? 0ul : mixed;
				optionalSum += isOptional ? mixed : 0ul;
				optionalCount += isOptional ? 1 : 0;
			}

			var hash = new FNV1aHash(Mix(Mix(requiredSum + (ulong)(count - optionalCount)) ^ optionalSum + (ulong)optionalCount) +
			                         (flexible ? 1ul : 0ul) + (isNullable ? 2ul : 0ul));

			if (ObjectHashToNodeIndexMap.TryGetValue(hash, out var nodeIndex))
				return nodeIndex;

			var start = Properties.Length;

			if (Properties.Capacity - start < count)
				Properties.SetCapacity(math.max(Properties.Capacity * 2, start + count));

			Properties.ResizeUninitialized(start + count);

			var required = Properties.GetUnsafePtr() + start;
			var optional = required + count - optionalCount;

			for (var i = 0; i < count; i++)
			{
				if (declared[i].IsOptional)
					*optional++ = declared[i].Property;
				else
					*required++ = declared[i].Property;
			}

			nodeIndex = Nodes.Length;
			Nodes.Add(RuntimeJsonSchemaNode.CreateObject(start, count - optionalCount, optionalCount, flexible).WithNullable(isNullable));
			ObjectHashToNodeIndexMap.Add(hash, nodeIndex);

			return nodeIndex;
		}

		private static ulong Mix(ulong value)
		{
			value = (value ^ value >> 32) * 0xD6E8_FEB8_6659_FD93ul;
			value = (value ^ value >> 32) * 0xD6E8_FEB8_6659_FD93ul;
			return value ^ value >> 32;
		}

		// The schema stores the key without its escapes. Equal keys have the same index
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private int GetOrAddKey(byte* text, int length, bool isPlain)
		{
			return Hint.Likely(isPlain) ? Tables->Keys.GetOrAdd(ref Keys, text, length) : GetOrAddDecodedKey(text, length);
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private int GetOrAddDecodedKey(byte* text, int length)
		{
			// Never longer than with the escapes
			var decoded = new UnsafeList<byte>(length, Allocator.TempJob);
			var reader = new JsonKeyReader<Utf8CodeUnits>(text, 0, length);

			for (var c = reader.Next(); c >= 0; c = reader.Next())
				decoded.AddNoResize((byte)c);

			var key = Tables->Keys.GetOrAdd(ref Keys, decoded.Ptr, decoded.Length);

			decoded.Dispose();
			return key;
		}

		/// <summary>The key whose opening quote is expected at <paramref name="index"/>, which moves past the closing one.</summary>
		/// <param name="range">Without the quotes.</param>
		/// <param name="isPlain">The key has nothing to decode.</param>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private bool ExtractKey(byte* data, int length, ref int index, out RangeInt range, out bool isPlain)
		{
			// Almost every key ends here. Any other one is read again below, which finds the errors too
			if (Hint.Likely(index < length && data[index] == '"'))
			{
				for (var chunkIndex = index + 1; length - chunkIndex >= 8; chunkIndex += 8)
				{
					var chunk = *(ulong*)(data + chunkIndex);
					var quotes = NarrowText.BytesEqualTo(chunk, (byte)'"');
					var others = NarrowText.NotPlainBytes(chunk);

					if ((quotes | others) == 0)
						continue;

					// No quote before the first other character
					if (quotes == 0 || (others & (quotes ^ (quotes - 1))) != 0)
						break;

					var quote = chunkIndex + (math.tzcnt(quotes) >> 3);

					isPlain = true;
					range = new RangeInt(index + 1, quote - index - 1);
					index = quote + 1;
					return true;
				}
			}

			isPlain = false;

			var end = ExtractAnyKey(index);
			range = new RangeInt(index + 1, end - index - 2);
			index = end;
			return end >= 0;
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private int ExtractAnyKey(int index)
		{
			if (index >= Length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingKey(index, out *Result.GetUnsafePtrWithoutChecks());
				return -1;
			}

			if (DataPtr[index] != '\"')
			{
				JsonOperationResult.ExpectedObjectKey(index, (char)DataPtr[index], out *Result.GetUnsafePtrWithoutChecks());
				return -1;
			}

			return JsonSchemaLeaves<Utf8CodeUnits>.SkipKey(DataPtr, Length, index, Result.GetUnsafePtrWithoutChecks());
		}

		// #unique [ ... ] or #unique(key) [ { ... } ]
		private bool ParseUniqueDeclaration(out int nodeIndex, bool isNullable)
		{
			nodeIndex = NativeJsonSchema.InvalidNodeIndex;

			var start = _index - 7;
			var key = NoUniqueKey;

			SkipWhitespaces();

			if (_index < Length && DataPtr[_index] == '(')
			{
				_index++;

				if (ExtractUniqueKey(out var range, out var isPlain) == false)
				{
					// A quoted key has its own errors
					if (Result.GetUnsafePtrWithoutChecks()->ErrorCode == JsonOperationError.None)
						JsonOperationResult.InvalidUniqueDeclaration(start, out *Result.GetUnsafePtrWithoutChecks());

					return false;
				}

				key = NoUniqueKey - 1 - Tables->Keys[GetOrAddKey(DataPtr + range.start, range.length, isPlain)].KeyOffset;
				SkipWhitespaces();
			}

			if (_index < Length && DataPtr[_index] == '[')
				return ParseArray(out nodeIndex, start, key, isNullable);

			JsonOperationResult.ValueIsNotAnArray(_index, out *Result.GetUnsafePtrWithoutChecks());
			return false;
		}

		// "id)" or "\"any key\")"
		private bool ExtractUniqueKey(out RangeInt range, out bool isPlain)
		{
			isPlain = false;
			SkipWhitespaces();

			if (_index < Length && DataPtr[_index] == '"')
			{
				if (ExtractKey(DataPtr, Length, ref _index, out range, out isPlain) == false)
					return false;
			}
			else
			{
				var start = _index;

				while (_index < Length && IsNameCharacter(DataPtr[_index]))
					_index++;

				range = new RangeInt(start, _index - start);

				if (range.length == 0)
					return false;
			}

			SkipWhitespaces();

			if (_index >= Length || DataPtr[_index] != ')')
				return false;

			_index++;
			return true;
		}

		// Any other character needs quotes around the key
		private static bool IsNameCharacter(byte c)
		{
			return (uint)((c | 0x20) - 'a') < 26u || (uint)(c - '0') < 10u || c == '_' || c == '-' || c >= 0x80;
		}

		private bool ParseArray(out int nodeIndex, int uniqueStart, int uniqueKey, bool isNullable)
		{
			nodeIndex = NativeJsonSchema.InvalidNodeIndex;

			if (++_depth >= ScopeDepthLimit)
			{
				JsonOperationResult.ScopeDepthLimitExceeded(_index, ScopeDepthLimit, out *Result.GetUnsafePtrWithoutChecks());
				goto RETURN_FALSE;
			}
			
			// Consume opening bracket
			_index++;

			if (ParseNode(out var elementNodeIndex, false) == false)
				goto RETURN_FALSE;

			SkipWhitespaces();

			if (_index >= Length || DataPtr[_index] != ']')
			{
				JsonOperationResult.UnexpectedEndWhileParsingArray(_index, out *Result.GetUnsafePtrWithoutChecks());
				goto RETURN_FALSE;
			}
			
			// Consume closing bracket
			_index++;
			
			var isUnique = uniqueStart >= 0;
			nodeIndex = GetOrAddNode(RuntimeJsonSchemaNode.CreateArray(elementNodeIndex, isUnique, uniqueKey).WithNullable(isNullable));

			if (isUnique)
				AddUniqueArray(nodeIndex, uniqueStart);

			_depth--;
			return true;
			RETURN_FALSE:
			_depth--;
			return false;
		}
		
		private bool ParseAnchorDeclaration(out int nodeIndex, bool isNullable)
		{
			nodeIndex = NativeJsonSchema.InvalidNodeIndex;
			
			if (_anchorDepth >= AnchorDepthLimit)
			{
				JsonOperationResult.ScopeDepthLimitExceeded(_index, AnchorDepthLimit, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			var startIndex = _index;

			while (_index < Length && DataPtr[_index] != (byte)')')
				_index++;

			if (_index == startIndex || _index >= Length)
			{
				JsonOperationResult.InvalidAnchorDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			var length = _index - startIndex;
			var name = Tables->Names.GetOrAdd(ref Names, DataPtr + startIndex, length);
			
			// Consume closing bracket
			_index++;
			
			if (Tables->Names.NodeOf(name) != NativeJsonSchema.InvalidNodeIndex)
			{
				JsonOperationResult.DuplicateAnchorDeclaration(startIndex, length, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}
			
			var localId = Tables->AddLocalId(NativeJsonSchema.InvalidNodeIndex, -1);
			Tables->Names.NodeOf(name) = localId;
			
			_anchorDepth++;
			var isParsed = ParseNode(out nodeIndex, false);
			_anchorDepth--;

			if (isParsed == false)
				return false;

			Tables->LocalIds.Ptr[~localId].Target = nodeIndex;
			Tables->Names.NodeOf(name) = nodeIndex;

			// The name is that of the declaration after it, which isn't nullable
			if (isNullable)
				nodeIndex = GetOrAddNullable(nodeIndex);

			return true;
		}

		private bool ParseDecimalDeclaration(out int nodeIndex, bool isNullable)
		{
			nodeIndex = NativeJsonSchema.InvalidNodeIndex;

			var data = DataPtr;
			var length = Length;
			var index = SkipWhitespaces(data, length, _index);

			var options = (JsonNumberOptions)0;
			var min = 0.0;
			var max = 0.0;

			// Limits are optional
			if (index >= length || data[index] != '(')
			{
				_index = index;
				nodeIndex = GetOrAddNode(RuntimeJsonSchemaNode.CreateNumber(options, min, max).WithNullable(isNullable));
				return true;
			}

			var openingBracket = index;

			// Consume opening bracket
			index++;

			while (true)
			{
				index = SkipWhitespaces(data, length, index);

				if (index < length && data[index] == ')')
					break;

				var isLimit = TryConsumeLimitName(data, length, ref index, ref options, out var isMin);

				index = SkipWhitespaces(data, length, index);

				if (isLimit == false || index >= length)
				{
					JsonOperationResult.InvalidDecimalDeclaration(index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				if (ParseDecimalBound(ref index, out var value) == false)
					return false;

				if (isMin)
					min = value;
				else
					max = value;

				index = SkipWhitespaces(data, length, index);

				if (index < length && data[index] == ',')
					index++;
			}

			// Limits no number can meet
			if ((options & JsonNumberOptions.MinBound) != 0 && (options & JsonNumberOptions.MaxBound) != 0 && min > max)
			{
				JsonOperationResult.InvalidDecimalDeclaration(openingBracket, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			// Consume closing bracket
			_index = index + 1;

			nodeIndex = GetOrAddNode(RuntimeJsonSchemaNode.CreateNumber(options, min, max).WithNullable(isNullable));
			return true;
		}

		// "min:" or "max:", each at most once. False if there is anything else
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool TryConsumeLimitName(byte* data, int length, ref int index, ref JsonNumberOptions options, out bool isMin)
		{
			isMin = false;

			if (index + 4 > length)
				return false;

			var name = *(uint*)(data + index);

			if (name != MinMagic && name != MaxMagic)
				return false;

			isMin = name == MinMagic;
			var option = isMin ? JsonNumberOptions.MinBound : JsonNumberOptions.MaxBound;

			if ((options & option) != 0)
				return false;

			options |= option;
			index += 4;
			return true;
		}

		// A limit of a decimal: at the '-' or the first digit
		private bool ParseDecimalBound(ref int index, out double value)
		{
			value = 0.0;

			var negative = DataPtr[index] == '-';

			if (negative)
				index++;

			if (index >= Length)
			{
				JsonOperationResult.InvalidDecimalDeclaration(index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			if (NumberParsingUtils.ParseDecimalNumber(DataPtr, Length, ref index, ref *Result.GetUnsafePtrWithoutChecks(),
				    out var integerRange, out var fractionRange, out var exponentRange) == false)
				return false;

			value = NumberParsingUtils.ParseFloat64(DataPtr, integerRange, fractionRange, exponentRange);

			if (value > double.MaxValue)
			{
				JsonOperationResult.DecimalNumberOverflow(index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			if (negative)
				value = -value;

			return true;
		}

		private bool ParseNumberDeclaration(out int nodeIndex, bool isNullable)
		{
			nodeIndex = NativeJsonSchema.InvalidNodeIndex;

			var data = DataPtr;
			var length = Length;
			var index = SkipWhitespaces(data, length, _index);

			var options = JsonNumberOptions.WholeNumber;
			var min = 0L;
			var max = 0L;

			// Limits are optional
			if (index >= length || data[index] != '(')
			{
				_index = index;
				nodeIndex = GetOrAddNode(RuntimeJsonSchemaNode.CreateNumber(options, min, max).WithNullable(isNullable));
				return true;
			}

			var openingBracket = index;

			// Consume opening bracket
			index++;

			while (true)
			{
				index = SkipWhitespaces(data, length, index);

				if (index < length && data[index] == ')')
					break;

				var isLimit = TryConsumeLimitName(data, length, ref index, ref options, out var isMin);

				index = SkipWhitespaces(data, length, index);

				if (isLimit == false || index >= length)
				{
					JsonOperationResult.InvalidNumberDeclaration(index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				if (ParseWholeBound(data, length, ref index, isMin, out var value) == false)
					return false;

				if (isMin)
					min = value;
				else
					max = value;

				index = SkipWhitespaces(data, length, index);

				if (index < length && data[index] == ',')
					index++;
			}

			if (Hint.Unlikely(_unsignedLimits != 0))
				return AddUnsignedNumber(openingBracket, index + 1, options, min, max, isNullable, out nodeIndex);

			// Limits no number can meet
			if ((options & JsonNumberOptions.MinBound) != 0 && (options & JsonNumberOptions.MaxBound) != 0 && min > max)
			{
				JsonOperationResult.InvalidNumberDeclaration(openingBracket, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			// Consume closing bracket
			_index = index + 1;

			nodeIndex = GetOrAddNode(RuntimeJsonSchemaNode.CreateNumber(options, min, max).WithNullable(isNullable));
			return true;
		}

		// With a limit above the range of a long. No integer type of C# has that and negative numbers, so it needs a minimum that isn't one
		[MethodImpl(MethodImplOptions.NoInlining)]
		private bool AddUnsignedNumber(int openingBracket, int end, JsonNumberOptions options, long min, long max, bool isNullable, out int nodeIndex)
		{
			var isMinUnsigned = (_unsignedLimits & JsonNumberOptions.MinBound) != 0;
			var isMaxUnsigned = (_unsignedLimits & JsonNumberOptions.MaxBound) != 0;
			_unsignedLimits = 0;

			if (isMaxUnsigned == false || (options & JsonNumberOptions.MinBound) == 0 || (isMinUnsigned == false && min < 0) || (ulong)min > (ulong)max)
			{
				nodeIndex = NativeJsonSchema.InvalidNodeIndex;
				JsonOperationResult.InvalidNumberDeclaration(openingBracket, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			_index = end;
			nodeIndex = GetOrAddNode(RuntimeJsonSchemaNode.CreateNumber((ulong)min, (ulong)max).WithNullable(isNullable));
			return true;
		}

		// A limit of a whole number: at the '-' or the first digit
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private bool ParseWholeBound(byte* data, int length, ref int index, bool isMin, out long value)
		{
			// Up to 7 digits and what follows them
			if (Hint.Likely(length - index >= 8))
			{
				var chunk = *(ulong*)(data + index);
				var digitCount = math.tzcnt(Int64Parser.NonDigitMaskUtf8(chunk)) >> 3;

				// No leading zero
				if (Hint.Likely((uint)(digitCount - 1) < 7u & ((byte)chunk != '0' | digitCount == 1)))
				{
					value = (long)Int64Parser.Parse8Digits((chunk & 0x0F0F_0F0F_0F0F_0F0Ful) << (64 - 8 * digitCount));
					index += digitCount;
					return true;
				}
			}

			index = ParseAnyWholeBound(index, isMin, out value);
			return index >= 0;
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private int ParseAnyWholeBound(int index, bool isMin, out long value)
		{
			value = 0L;

			var negative = DataPtr[index] == '-';

			if (negative)
				index++;

			var isNumber = index < Length && (uint)(DataPtr[index] - '0') <= 9u;
			var digitCount = isNumber ? Int64Parser.GetNumberLength(DataPtr + index, Length - index, negative) : 0;

			if (digitCount == 0)
			{
				if (isNumber && negative == false &&
				    JsonUnsignedNumbers<Utf8CodeUnits>.TryRead(DataPtr, Length, index, out digitCount, out var unsigned))
				{
					_unsignedLimits |= isMin ? JsonNumberOptions.MinBound : JsonNumberOptions.MaxBound;
					value = (long)unsigned;
					return index + digitCount;
				}

				JsonOperationResult.InvalidNumberDeclaration(index, out *Result.GetUnsafePtrWithoutChecks());
				return -1;
			}

			var magnitude = Int64Parser.ParseDigits(DataPtr + index, digitCount);
			value = negative ? unchecked(-magnitude) : magnitude;
			return index + digitCount;
		}

		private bool ParseReferenceDeclaration(out int nodeIndex, bool isNullable)
		{
			nodeIndex = NativeJsonSchema.InvalidNodeIndex;

			var startIndex = _index;

			while (_index < Length && DataPtr[_index] != (byte)')')
				_index++;

			var length = _index - startIndex;
			
			if (length == 0 || _index >= Length)
			{
				JsonOperationResult.InvalidReferenceDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}
			
			var name = Tables->Names.GetOrAdd(ref Names, DataPtr + startIndex, length);
			
			// Consume closing bracket
			_index++;

			nodeIndex = Tables->Names.NodeOf(name);

			if (nodeIndex == NativeJsonSchema.InvalidNodeIndex)
			{
				nodeIndex = Tables->AddLocalId(NativeJsonSchema.InvalidNodeIndex, name);
				Tables->Names.ReferenceStartOf(name) = startIndex;
			}

			if (isNullable)
				nodeIndex = GetOrAddNullable(nodeIndex);

			return true;
		}
		
		private bool ParseStringDeclaration(out int nodeIndex, bool isNullable)
		{
			nodeIndex = NativeJsonSchema.InvalidNodeIndex;
			
			SkipWhitespaces();
			
			// Perfectly valid string declaration
			if (_index >= Length || DataPtr[_index] != '(')
			{
				nodeIndex = GetOrAddNode(RuntimeJsonSchemaNode.CreateString(0, 0, 0).WithNullable(isNullable));
				return true;
			}
			
			var openingBracket = _index;

			// Consume opening bracket
			_index++;

			JsonStringOptions options = 0;
			var isEmptySet = false;
			var min = 0u;
			var max = 0u;

			while (true)
			{
				SkipWhitespaces();

				if (_index >= Length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				if (DataPtr[_index] == ')')
					break;

				var chunk = LoadChunk();
				bool isValid;

				if (isEmptySet == false && (chunk & SixSymbolMask) == EmptyMagic)
				{
					_index += 6;
					isEmptySet = true;
					isValid = ParseEmptyOption(ref options);
				}
				else if ((options & JsonStringOptions.MinLength) == 0 && (uint)chunk == MinMagic)
				{
					_index += 4;
					options |= JsonStringOptions.MinLength;
					isValid = ParseStringLimit(out min);
				}
				else if ((options & JsonStringOptions.MaxLength) == 0 && (uint)chunk == MaxMagic)
				{
					_index += 4;
					options |= JsonStringOptions.MaxLength;
					isValid = ParseStringLimit(out max);
				}
				else
				{
					// An unknown option, or one given twice
					isValid = false;
				}

				if (isValid == false)
				{
					JsonOperationResult.InvalidStringDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				SkipWhitespaces();

				if (_index < Length && DataPtr[_index] == ',')
					_index++;
			}

			// Limits no string can meet, or that say less than they seem to: "min: 0" doesn't allow empty strings
			var canBeEmpty = (options & JsonStringOptions.CanBeEmpty) != 0;
			var hasMin = (options & JsonStringOptions.MinLength) != 0;
			var hasMax = (options & JsonStringOptions.MaxLength) != 0;
			var shortest = hasMin ? min : canBeEmpty ? 0u : 1u;

			if (hasMin && (canBeEmpty || min == 0) || hasMax && max < shortest)
			{
				JsonOperationResult.ConflictingStringLimits(openingBracket, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			// Consume closing bracket
			_index++;

			nodeIndex = GetOrAddNode(RuntimeJsonSchemaNode.CreateString(options, min, max).WithNullable(isNullable));
			return true;
		}

		// The value after "empty:"
		private bool ParseEmptyOption(ref JsonStringOptions options)
		{
			SkipWhitespaces();

			var remaining = Length - _index;

			if (remaining >= 4 && *(uint*)(DataPtr + _index) == TrueMagic)
			{
				_index += 4;
				options |= JsonStringOptions.CanBeEmpty;
				return true;
			}

			if (remaining >= 5 && (LoadChunk() & FiveSymbolMask) == FalseMagic)
			{
				_index += 5;
				return true;
			}

			return false;
		}

		// The value after "min:" or "max:": digits, at most int.MaxValue (no input is longer)
		private bool ParseStringLimit(out uint limit)
		{
			SkipWhitespaces();

			var start = _index;
			var value = 0L;

			while (_index < Length && (uint)(DataPtr[_index] - '0') <= 9u)
			{
				value = value * 10 + (DataPtr[_index] - '0');

				if (value > int.MaxValue)
				{
					limit = 0;
					return false;
				}

				_index++;
			}

			limit = (uint)value;
			return _index > start;
		}

		// The next 8 bytes, zeros past the end of the text
		private ulong LoadChunk()
		{
			var remaining = Length - _index;

			if (remaining >= 8)
				return *(ulong*)(DataPtr + _index);

			var chunk = 0ul;

			for (var i = remaining - 1; i >= 0; i--)
				chunk = chunk << 8 | DataPtr[_index + i];

			return chunk;
		}

		private int GetOrAddNode(in RuntimeJsonSchemaNode node) => Tables->GetOrAddNode(ref Nodes, node);

		private void SkipWhitespaces()
		{
			_index = SkipWhitespaces(DataPtr, Length, _index);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int SkipWhitespaces(byte* data, int length, int index)
		{
			return JsonTextSearch<Utf8CodeUnits>.SkipWhitespaces(data, length, index);
		}
	}
}
