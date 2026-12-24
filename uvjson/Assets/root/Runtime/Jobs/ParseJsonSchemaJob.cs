using System;
using System.Collections.Generic;
using Saesentsessis.Json.Schema.Runtime;
using Saesentsessis.Json.Schema.Utils;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
#if UNITY_6000_0_OR_NEWER == false
using EntityId = System.Int32;
#endif

namespace Saesentsessis.Json.Schema.Jobs
{
	// ToDo: refactor this job from recursive parser to a stack based one.
	[BurstCompile(DisableSafetyChecks = true)]
	public unsafe partial struct ParseJsonSchemaJob : IJob
	{
		#region Constants
		
		private const int ScopeDepthLimit = 64;
		
		const ulong SevenSymbolMask = 0x00FFFFFFFFFFFFFF;
		const ulong SixSymbolMask = 0x0000FFFFFFFFFFFF;
		const ulong FiveSymbolMask = 0x000000FFFFFFFFFF;
			
		// 'a'(0x61), 'n'(0x6E), 'c'(0x63), 'h'(0x68), 'o'(0x6F), 'r'(0x72), '('(0x28)
		const ulong AnchorMagic = 0x0028726F68636E61;
		// 'b'(0x62), 'o'(0x6F), 'o'(0x6F), 'l'(0x6C)
		const uint BoolMagic = 0x6C6F6F62;
		// 'd'(0x64), 'e'(0x65), 'c'(0x63), 'i'(0x69), 'm'(0x6D), 'a'(0x61), 'l'(0x6C),
		const ulong DecimalMagic = 0x006C616D69636564;
		// 'f'(0x66), 'l'(0x6C), 'e'(0x65), 'x'(0x78), 'i'(0x69), 'b'(0x62), 'l'(0x6C), 'e'(0x65)
		const ulong FlexibleMagic = 0x656C626978656C66;
		// 'n'(0x6E), 'u'(0x75), 'l'(0x6C), 'l'(0x6C)
		const uint NullMagic = 0x6C6C756E;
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
		public NativeHashMap<int, int> AnchorHashToNodeIndexMap;

		public NativeHashMap<RuntimeJsonSchemaNode, int> NodeIndexMap;
		public NativeHashMap<int, int> LocalIdToNodeIndexMap;
		public NativeHashMap<int, int> LocalIdToAnchorHashMap;
		public NativeHashMap<int, RangeInt> RefHashToByteRange;
		public NativeHashMap<FNV1aHash, int> ObjectHashToNodeIndexMap;
		public NativeReference<int> LastUnresolvedId;

		private int _nextUnresolvedId;
		private int _index;
		private int _depth;
		
		public void Execute()
		{
			_nextUnresolvedId = LastUnresolvedId.Value;
			
			if (ParseNode(out _) == false)
				return;
			
			ResolveReferences();

			LastUnresolvedId.Value = _nextUnresolvedId;
		}

		private bool ResolveReferences()
		{
			var propertiesPtr = Properties.GetUnsafePtr();
			
			for (var propertyIndex = Properties.Length - 1; propertyIndex >= 0; propertyIndex--)
			{
				ref var property = ref propertiesPtr[propertyIndex];
				
				if (property.NodeIndex >= 0)
					continue;

				if (LocalIdToNodeIndexMap.TryGetValue(property.NodeIndex, out var resolvedNodeIndex) == false)
				{
					var hash = LocalIdToAnchorHashMap[property.NodeIndex];

					if (AnchorHashToNodeIndexMap.TryGetValue(hash, out resolvedNodeIndex))
					{
						property = new RuntimeJsonSchemaProperty(property.GetHashCode(), resolvedNodeIndex);
						continue;
					}
					
					var range = RefHashToByteRange[hash];
					JsonOperationResult.FoundUnresolvedReference(range.start, range.length, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}
				
				property = new RuntimeJsonSchemaProperty(property.GetHashCode(), resolvedNodeIndex);
			}

			var nodesPtr = Nodes.GetUnsafePtr();
			
			for (var nodeIndex = Nodes.Length - 1; nodeIndex >= 0; nodeIndex--)
			{
				ref var node = ref nodesPtr[nodeIndex];
				
				if (node.Type != JsonSchemaType.Array || node.ArrayElementSchemaIndex >= 0)
					continue;

				if (LocalIdToNodeIndexMap.TryGetValue(node.ArrayElementSchemaIndex, out var resolvedNodeIndex) == false)
				{
					var hash = LocalIdToAnchorHashMap[node.ArrayElementSchemaIndex];

					if (AnchorHashToNodeIndexMap.TryGetValue(hash, out resolvedNodeIndex))
					{
						node = RuntimeJsonSchemaNode.CreateArray(resolvedNodeIndex, node.EnforceUniqueElements);
						continue;
					}
					
					var range = RefHashToByteRange[LocalIdToAnchorHashMap[node.ArrayElementSchemaIndex]];
					JsonOperationResult.FoundUnresolvedReference(range.start, range.length, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				node = RuntimeJsonSchemaNode.CreateArray(resolvedNodeIndex, node.EnforceUniqueElements);
			}

			return true;
		}

		private bool ParseNode(out int index)
		{
			SkipWhitespaces();

			if (_index >= Length)
			{
				index = GetOrAddNode(RuntimeJsonSchemaNode.Null);
				return true;
			}

			switch (DataPtr[_index])
			{
				case (byte)'{':
					return ParseObject(out index, false);
				case (byte)'[':
					return ParseArray(out index);
				case (byte)'#':
					return ParseDeclaration(out index);
				default:
					index = NativeJsonSchema.InvalidNodeIndex;
					JsonOperationResult.InvalidRootToken(_index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
			}
		}

		private bool ParseDeclaration(out int index)
		{
			index = NativeJsonSchema.InvalidNodeIndex;
			
			// Consume hash symbol
			_index++;
			
			// Ensure buffer holds at least 4 characters (minimal hash-prepended declaration) 
			if (_index + 4 > Length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}
			
			var c = *(ulong*)(DataPtr + _index);
			
			switch ((byte)c)
			{
				case 0x61: // 'a'
					if (_index + 7 < Length && (c & SevenSymbolMask) == AnchorMagic)
					{
						_index += 7;
						return ParseAnchorDeclaration(out index);
					}
					break;

				case 0x62: // 'b'
					if ((uint)c == BoolMagic)
					{
						_index += 4;
						index = GetOrAddNode(RuntimeJsonSchemaNode.Boolean);
						return true;
					}
					break;

				case 0x64: // 'd'
					if (_index + 7 <= Length && (c & SevenSymbolMask) == DecimalMagic)
					{
						_index += 7;
						return ParseDecimalDeclaration(out index);
					}
					break;
				
				case 0x66: // 'f'
					// We must ensure that there are at least 10 symbols left (flexible{})
					if (_index + 10 < Length && c == FlexibleMagic)
					{
						_index += 8;
						SkipWhitespaces();

						if (_index < Length && DataPtr[_index] == '{')
							return ParseObject(out index, true);
						
						JsonOperationResult.ValueIsNotAnObject(_index, out *Result.GetUnsafePtrWithoutChecks());
						return false;
					}
					break;

				case 0x6E: // 'n' (Collides for 'null' and 'number', we check both)
					if ((uint)c == NullMagic)
					{
						_index += 4;
						index = GetOrAddNode(RuntimeJsonSchemaNode.Null);
						return true;
					}
					
					if (_index + 6 <= Length && (c & SixSymbolMask) == NumberMagic)
					{
						_index += 6;
						return ParseNumberDeclaration(out index);
					}
					break;

				case 0x72: // 'r'
					if ((uint)c == RefMagic)
					{
						_index += 4;
						return ParseReferenceDeclaration(out index);
					}
					break;

				case 0x73: // 's'
					if (_index + 6 <= Length && (c & SixSymbolMask) == StringMagic)
					{
						_index += 6;
						return ParseStringDeclaration(out index);
					}
					break;

				case 0x75: // 'u'
					// We must ensure that there are at least 13 symbols left (unique[#null])
					if (_index + 13 < Length && (c & SixSymbolMask) == UniqueMagic)
					{
						_index += 6;
						SkipWhitespaces();

						if (_index < Length && DataPtr[_index] == '[')
							return ParseArray(out index);
						
						JsonOperationResult.ValueIsNotAnArray(_index, out *Result.GetUnsafePtrWithoutChecks());
						return false;
					}
					break;
			}

			// Unrecognized declaration
			JsonOperationResult.InvalidDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
			return false;
		}
		
		private bool ParseObject(out int nodeIndex, bool flexible)
		{
			nodeIndex = NativeJsonSchema.InvalidNodeIndex;

			UnsafeList<RuntimeJsonSchemaProperty> requiredProperties = default;
			UnsafeList<RuntimeJsonSchemaProperty> optionalProperties = default;
			
			if (++_depth >= ScopeDepthLimit)
			{
				JsonOperationResult.ScopeDepthLimitExceeded(_index, ScopeDepthLimit, out *Result.GetUnsafePtrWithoutChecks());
				goto RETURN_FALSE;
			}
			
			// Consume opening bracket
			_index++;
			SkipWhitespaces();

			if (_index >= Length)
			{
				JsonOperationResult.InvalidObjectSchema(_index, out *Result.GetUnsafePtrWithoutChecks());
				goto RETURN_FALSE;
			}

			// Empty object is valid declaration
			if (DataPtr[_index] == (byte)'}')
			{
				_index++;
				nodeIndex = GetOrAddNode(RuntimeJsonSchemaNode.CreateObject(0, 0, 0, flexible));
				goto RETURN_TRUE;
			}

			requiredProperties = new UnsafeList<RuntimeJsonSchemaProperty>(4, Allocator.Temp);
			optionalProperties = new UnsafeList<RuntimeJsonSchemaProperty>(4, Allocator.Temp);

			while (_index < Length)
			{
				RangeInt range;
				int propertyNodeIndex;
				int hash;
				
				SkipWhitespaces();
				
				if (_index >= Length)
					break;
				
				if (DataPtr[_index] == (byte)'#')
				{
					_index++;
					
					if (_index + 8 > Length || *(ulong*)(DataPtr + _index) != OptionalMagic)
					{
						JsonOperationResult.InvalidOptionalDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
						goto RETURN_FALSE;
					}

					_index += 8;
					if (ExtractKey(out range) == false)
						goto RETURN_FALSE;
					
					SkipWhitespaces();
					
					if (_index >= Length || DataPtr[_index] != (byte)':')
					{
						JsonOperationResult.ExpectedColon(_index, (char)DataPtr[_index], out *Result.GetUnsafePtrWithoutChecks());
						goto RETURN_FALSE;
					}

					// Consume ':'
					_index++;

					if (ParseNode(out propertyNodeIndex) == false)
						goto RETURN_FALSE;

					hash = StringUtils.CalculateFNV1aHash(new ReadOnlySpan<byte>(DataPtr + range.start, range.length));
					optionalProperties.Add(new RuntimeJsonSchemaProperty(hash, propertyNodeIndex));
					goto LOOP_END;
				}

				if (ExtractKey(out range) == false)
					goto RETURN_FALSE;
				
				SkipWhitespaces();

				if (_index >= Length || DataPtr[_index] != (byte)':')
				{
					JsonOperationResult.ExpectedColon(_index, (char)DataPtr[_index], out *Result.GetUnsafePtrWithoutChecks());
					goto RETURN_FALSE;
				}

				// Consume ':'
				_index++;

				if (ParseNode(out propertyNodeIndex) == false)
					goto RETURN_FALSE;

				hash = StringUtils.CalculateFNV1aHash(new ReadOnlySpan<byte>(DataPtr + range.start, range.length));
				requiredProperties.Add(new RuntimeJsonSchemaProperty(hash, propertyNodeIndex));
				
				LOOP_END:
				SkipWhitespaces();

				if (_index >= Length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingObject(_index, out *Result.GetUnsafePtrWithoutChecks());
					goto RETURN_FALSE;
				}

				switch (DataPtr[_index])
				{
					case (byte)',':
						_index++;
						continue;
					case (byte)'}':
						_index++;
						
						var objectHash = FNV1aHash.Default;
						CombineInHashOrder(ref objectHash, requiredProperties);
						CombineInHashOrder(ref objectHash, optionalProperties);

						objectHash.Combine(requiredProperties.Length);
						objectHash.Combine(optionalProperties.Length);
						objectHash.Combine(flexible ? 1 : -1);

						if (ObjectHashToNodeIndexMap.TryGetValue(objectHash, out nodeIndex))
							goto RETURN_TRUE;
						
						var delta = requiredProperties.Length + optionalProperties.Length;

						if (Properties.Capacity - Properties.Length < delta)
							Properties.SetCapacity(math.max(Properties.Capacity * 2, Properties.Capacity + delta));

						var propertiesStart = Properties.Length;
						Properties.AddRangeNoResize(requiredProperties.Ptr, requiredProperties.Length);
						Properties.AddRangeNoResize(optionalProperties.Ptr, optionalProperties.Length);

						nodeIndex = Nodes.Length;
						Nodes.Add(RuntimeJsonSchemaNode.CreateObject(propertiesStart, requiredProperties.Length,
							optionalProperties.Length, flexible));
						ObjectHashToNodeIndexMap.Add(objectHash, nodeIndex);
						
						goto RETURN_TRUE;
					default:
						JsonOperationResult.InvalidObjectContinuation(_index, (char)DataPtr[_index], out *Result.GetUnsafePtrWithoutChecks());
						goto RETURN_FALSE;
				}
			}
			
			JsonOperationResult.UnexpectedEndWhileParsingObject(_index, out *Result.GetUnsafePtrWithoutChecks());
			
			RETURN_FALSE:
			if (requiredProperties.IsCreated)
				requiredProperties.Dispose();
			if (optionalProperties.IsCreated)
				optionalProperties.Dispose();
			
			_depth--;
			return false;
			RETURN_TRUE:
			if (requiredProperties.IsCreated)
				requiredProperties.Dispose();
			if (optionalProperties.IsCreated)
				optionalProperties.Dispose();
			
			_depth--;
			return true;
		}

		private bool ExtractKey(out RangeInt range)
		{
			range = default;
			
			SkipWhitespaces();

			if (_index >= Length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingKey(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}
			
			if (DataPtr[_index] != '\"')
			{
				JsonOperationResult.ExpectedObjectKey(_index, (char)DataPtr[_index], out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			// Consume opening quote
			range = new RangeInt(++_index, 0);
			
			if (_index >= Length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingKey(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}
			
			var c = DataPtr[_index];

			if (ParsingUtils.IsAsciiLetter(c) == false && c != (byte)'_')
			{
				JsonOperationResult.InvalidValueToken(_index, (char)c, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			_index++;
			
			while (_index < Length)
			{
				c = DataPtr[_index];

				if (ParsingUtils.IsAsciiDigit(c) || ParsingUtils.IsAsciiLetter(c) || c == (byte)'_')
				{
					_index++;
					continue;
				}

				if (c != '\"')
				{
					JsonOperationResult.InvalidValueToken(_index, (char)c, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				range.length = _index - range.start;
				_index++; // Consume closing quote
				return true;
			}

			JsonOperationResult.UnexpectedEndWhileParsingKey(_index, out *Result.GetUnsafePtrWithoutChecks());
			return false;
		}
		
		private bool ParseArray(out int nodeIndex)
		{
			nodeIndex = NativeJsonSchema.InvalidNodeIndex;

			if (++_depth >= ScopeDepthLimit)
			{
				JsonOperationResult.ScopeDepthLimitExceeded(_index, ScopeDepthLimit, out *Result.GetUnsafePtrWithoutChecks());
				goto RETURN_FALSE;
			}
			
			// Consume opening bracket
			_index++;

			if (ParseNode(out var elementNodeIndex) == false)
				goto RETURN_FALSE;

			SkipWhitespaces();

			if (_index >= Length || DataPtr[_index] != ']')
			{
				JsonOperationResult.UnexpectedEndWhileParsingArray(_index, out *Result.GetUnsafePtrWithoutChecks());
				goto RETURN_FALSE;
			}
			
			// Consume closing bracket
			_index++;
			
			nodeIndex = GetOrAddNode(RuntimeJsonSchemaNode.CreateArray(elementNodeIndex));
			_depth--;
			return true;
			RETURN_FALSE:
			_depth--;
			return false;
		}
		
		private bool ParseAnchorDeclaration(out int nodeIndex)
		{
			nodeIndex = NativeJsonSchema.InvalidNodeIndex;
			
			var startIndex = _index;

			while (_index < Length && DataPtr[_index] != (byte)')')
				_index++;

			if (_index - startIndex == 0)
			{
				JsonOperationResult.InvalidAnchorDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			var length = _index - startIndex;
			var hash = StringUtils.CalculateFNV1aHash(new ReadOnlySpan<byte>(DataPtr + startIndex, length));
			
			// Consume closing bracket
			_index++;
			
			if (AnchorHashToNodeIndexMap.ContainsKey(hash))
			{
				JsonOperationResult.DuplicateAnchorDeclaration(startIndex, length, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}
			
			var localId = --_nextUnresolvedId;
			AnchorHashToNodeIndexMap[hash] = localId;
			
			if (ParseNode(out nodeIndex) == false)
				return false;

			LocalIdToNodeIndexMap[localId] = nodeIndex;
			AnchorHashToNodeIndexMap[hash] = nodeIndex;
			return true;
		}

		private bool ParseDecimalDeclaration(out int nodeIndex)
		{
			nodeIndex = NativeJsonSchema.InvalidNodeIndex;
			
			SkipWhitespaces();

			// Perfectly valid decimal declaration
			if (_index >= Length || DataPtr[_index] != '(')
			{
				nodeIndex = GetOrAddNode(RuntimeJsonSchemaNode.CreateNumber(0, 0.0, 0.0));
				return true;
			}
			
			// Consume opening bracket
			_index++;

			var min = 0.0;
			var max = 0.0;
			JsonNumberOptions options = 0;

			while (_index < Length)
			{
				SkipWhitespaces();
				
				if (_index >= Length)
					break;
				
				if (DataPtr[_index] == ')')
				{
					_index++;
					nodeIndex = GetOrAddNode(RuntimeJsonSchemaNode.CreateNumber(options, min, max));
					return true;
				}
				
				if (_index + 4 > Length)
					break;
				
				var c = *(uint*)(DataPtr + _index);
				
				if (c == MinMagic)
				{
					_index += 4;
					SkipWhitespaces();

					if (_index >= Length)
						break;
					
					var negative = false;
					if (DataPtr[_index] == '-')
					{
						negative = true;
						_index++;
					}

					if (_index >= Length)
						break;
				
					if (NumberParsingUtils.ParseDecimalNumber(DataPtr, Length, ref _index, ref *Result.GetUnsafePtrWithoutChecks(),
						    out var integerRange, out var fractionRange, out var exponentRange) == false)
						return false;

					if (exponentRange.length > 3)
					{
						JsonOperationResult.DecimalNumberOverflow(_index, out *Result.GetUnsafePtrWithoutChecks());
						return false;
					}
				
					if (integerRange.length > 309)
						min = negative ? double.NegativeInfinity : double.PositiveInfinity;
					else
						min = negative
							? -NumberParsingUtils.ParseFloat64(DataPtr, integerRange, fractionRange, exponentRange)
							: NumberParsingUtils.ParseFloat64(DataPtr, integerRange, fractionRange, exponentRange);
				
					options |= JsonNumberOptions.MinBound;
				}
				else if (c == MaxMagic)
				{
					_index += 4;
					SkipWhitespaces();

					if (_index >= Length)
						break;
					
					var negative = false;
					if (DataPtr[_index] == '-')
					{
						negative = true;
						_index++;
					}

					if (_index >= Length)
						break;
				
					if (NumberParsingUtils.ParseDecimalNumber(DataPtr, Length, ref _index, ref *Result.GetUnsafePtrWithoutChecks(),
						    out var integerRange, out var fractionRange, out var exponentRange) == false)
						return false;

					if (exponentRange.length > 3)
					{
						JsonOperationResult.DecimalNumberOverflow(_index, out *Result.GetUnsafePtrWithoutChecks());
						return false;
					}

					if (integerRange.length > 309)
						max = negative ? double.NegativeInfinity : double.PositiveInfinity;
					else
						max = negative
							? -NumberParsingUtils.ParseFloat64(DataPtr, integerRange, fractionRange, exponentRange)
							: NumberParsingUtils.ParseFloat64(DataPtr, integerRange, fractionRange, exponentRange);
				
					options |= JsonNumberOptions.MaxBound;
				}
				else
					break;
				
				SkipWhitespaces();
				
				if (_index >= Length)
					break;
				
				if (DataPtr[_index] == ',')
					_index++;
			}
			
			JsonOperationResult.InvalidDecimalDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
			return false;
		}

		private bool ParseNumberDeclaration(out int nodeIndex)
		{
			nodeIndex = NativeJsonSchema.InvalidNodeIndex;

			SkipWhitespaces();
			
			// Perfectly valid number declaration
			if (_index >= Length || DataPtr[_index] != '(')
			{
				nodeIndex = GetOrAddNode(RuntimeJsonSchemaNode.CreateNumber(JsonNumberOptions.WholeNumber, 0.0, 0.0));
				return true;
			}

			// Consume opening bracket
			_index++;

			var min = 0L;
			var max = 0L;
			var options = JsonNumberOptions.WholeNumber;

			while (_index < Length)
			{
				SkipWhitespaces();
				
				if (_index >= Length)
					break;
				
				if (DataPtr[_index] == ')')
				{
					_index++;
					nodeIndex = GetOrAddNode(RuntimeJsonSchemaNode.CreateNumber(options, min, max));
					return true;
				}
				
				if (_index + 4 > Length)
					break;
				
				var c = *(uint*)(DataPtr + _index);

				if (c == MinMagic)
				{
					_index += 4;
					SkipWhitespaces();
				
					if (_index >= Length)
						break;
				
					var negative = false;
					if (DataPtr[_index] == '-')
					{
						negative = true;
						_index++;
					}

					if (_index >= Length)
						break;

					var digitCount = Int64Parser.GetNumberLength(DataPtr + _index, Length, negative);
					var integerRange = new RangeInt(_index, digitCount);
					_index += digitCount;
					
					// if (NumberParsingUtils.ParseWholeNumber(DataPtr, Length, ref _index,
					// 	    ref *Result.GetUnsafePtrWithoutChecks(), out var integerRange) == false)
					// 	return false;

					if (digitCount == 0)
					{
						JsonOperationResult.InvalidNumberDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
						return false;
					}
					
					// if (integerRange.length > 19)
					// {
					// 	JsonOperationResult.WholeNumberOverflow(_index, out *Result.GetUnsafePtrWithoutChecks());
					// 	return false;
					// }

					min = negative
						? -Int64Parser.ParseDigits(DataPtr + integerRange.start, integerRange.length)
						: Int64Parser.ParseDigits(DataPtr + integerRange.start, integerRange.length);
					
					// min = negative
					// 	? -NumberParsingUtils.ParseInt64(DataPtr, integerRange)
					// 	: NumberParsingUtils.ParseInt64(DataPtr, integerRange);
					options |= JsonNumberOptions.MinBound;
				}
				else if (c == MaxMagic)
				{
					_index += 4;
					SkipWhitespaces();

					if (_index >= Length)
						break;
				
					var negative = false;
					if (DataPtr[_index] == '-')
					{
						negative = true;
						_index++;
					}

					if (_index >= Length)
						break;
				
					var digitCount = Int64Parser.GetNumberLength(DataPtr + _index, Length, negative);
					var integerRange = new RangeInt(_index, digitCount);
					_index += digitCount;
					
					if (digitCount == 0)
					{
						JsonOperationResult.InvalidNumberDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
						return false;
					}
					
					// if (NumberParsingUtils.ParseWholeNumber(DataPtr, Length, ref _index,
					// 	    ref *Result.GetUnsafePtrWithoutChecks(), out var integerRange) == false)
					// 	return false;

					// if (integerRange.length > 19)
					// {
					// 	JsonOperationResult.WholeNumberOverflow(_index, out *Result.GetUnsafePtrWithoutChecks());
					// 	return false;
					// }

					max = negative
						? -Int64Parser.ParseDigits(DataPtr + integerRange.start, integerRange.length)
						: Int64Parser.ParseDigits(DataPtr + integerRange.start, integerRange.length);
					
					// max = negative
					// 	? -NumberParsingUtils.ParseInt64(DataPtr, integerRange)
					// 	: NumberParsingUtils.ParseInt64(DataPtr, integerRange);
					options |= JsonNumberOptions.MaxBound;
				}
				else
					break;
				
				SkipWhitespaces();
				
				if (_index >= Length)
					break;
				
				if (DataPtr[_index] == ',')
					_index++;
			}
			
			JsonOperationResult.InvalidNumberDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
			return false;
		}

		private bool ParseReferenceDeclaration(out int nodeIndex)
		{
			nodeIndex = NativeJsonSchema.InvalidNodeIndex;

			var startIndex = _index;

			while (_index < Length && DataPtr[_index] != (byte)')')
				_index++;

			var length = _index - startIndex;
			
			if (length <= 0)
			{
				JsonOperationResult.InvalidReferenceDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}
			
			var hash = StringUtils.CalculateFNV1aHash(new ReadOnlySpan<byte>(DataPtr + startIndex, length));
			
			// Consume closing bracket
			_index++;
			
			if (AnchorHashToNodeIndexMap.TryGetValue(hash, out nodeIndex))
				return true;

			nodeIndex = --_nextUnresolvedId;
			RefHashToByteRange[hash] = new RangeInt(startIndex, length);
			LocalIdToAnchorHashMap[nodeIndex] = hash;
			return true;
		}
		
		private bool ParseStringDeclaration(out int nodeIndex)
		{
			nodeIndex = NativeJsonSchema.InvalidNodeIndex;
			
			SkipWhitespaces();
			
			// Perfectly valid string declaration
			if (_index >= Length || DataPtr[_index] != '(')
			{
				nodeIndex = GetOrAddNode(RuntimeJsonSchemaNode.CreateString(0, 0, 0));
				return true;
			}
			
			// Consume opening bracket
			_index++;

			if (_index + 6 >= Length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			if ((*(ulong*)(DataPtr + _index) & SixSymbolMask) != EmptyMagic)
			{
				JsonOperationResult.InvalidStringDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}
			
			// Consume "empty:"
			_index += 6;
			SkipWhitespaces();
			
			var delta = Length - _index;

			if (delta == 0)
			{
				JsonOperationResult.UnexpectedEndWhileParsingDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			bool canBeEmpty;
			switch (delta)
			{
				// Consume "true"
				case >= 4 when *(uint*)(DataPtr + _index) == TrueMagic:
					_index += 4;
					canBeEmpty = true;
					break;
				// Consume "false"
				case >= 5 when (*(ulong*)(DataPtr + _index) & FiveSymbolMask) == FalseMagic:
					_index += 5;
					canBeEmpty = false;
					break;
				default:
					JsonOperationResult.InvalidStringDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
			}
			
			SkipWhitespaces();

			if (_index >= Length || DataPtr[_index] != ')')
			{
				JsonOperationResult.InvalidStringDeclaration(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			// Consume closing bracket
			_index++;
			
			nodeIndex = GetOrAddNode(RuntimeJsonSchemaNode.CreateString(JsonStringOptions.CanBeEmpty, 0, 0));
			return true;
		}
		
		private int GetOrAddNode(in RuntimeJsonSchemaNode node)
		{
			if (NodeIndexMap.TryGetValue(node, out var nodeIndex))
			    return nodeIndex;

			nodeIndex = Nodes.Length;
			Nodes.Add(node);
			NodeIndexMap[node] = nodeIndex;
			
			return nodeIndex;
		}

		private void SkipWhitespaces()
		{
			while (_index < Length)
			{
				var c = DataPtr[_index];

				// c is ' ' or '\t' or '\r' or '\n'
				if (c is 0x20 or 0x09 or 0x0d or 0x0a)
				{
					_index++;
					continue;
				}

				break;
			}
		}
		
		// An object's hash doesn't depend on its key order, so objects with the same keys share a node. The properties
		// themselves stay in declaration order (required ones first): documents usually list keys in that order, and
		// the two-stage validator tries the property after the last one matched before searching
		private static void CombineInHashOrder(ref FNV1aHash hash, in UnsafeList<RuntimeJsonSchemaProperty> properties)
		{
			var sorted = new UnsafeList<RuntimeJsonSchemaProperty>(properties.Length, Allocator.Temp);
			sorted.AddRangeNoResize(properties.Ptr, properties.Length);
			sorted.Sort(new PropertyHashComparer());

			foreach (var property in sorted)
			{
				hash.Combine(property.GetHashCode());
				hash.Combine(property.NodeIndex);
			}

			sorted.Dispose();
		}

		private struct PropertyHashComparer : IComparer<RuntimeJsonSchemaProperty> 
		{
			public int Compare(RuntimeJsonSchemaProperty x, RuntimeJsonSchemaProperty y)
			{
				return x.GetHashCode().CompareTo(y.GetHashCode());
			}
		}
	}
}