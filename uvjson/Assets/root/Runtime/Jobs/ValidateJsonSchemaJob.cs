using System;
using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Runtime;
using Saesentsessis.Json.Schema.Utils;
using Saesentsessis.Json.Schema.Authoring;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Jobs
{
	// ToDo: refactor this job from recursive validator to a stack based one.
	
	[BurstCompile(DisableSafetyChecks = true)]
	public unsafe partial struct ValidateJsonSchemaJob : IJob
	{
		private const int ScopeDepthLimit = 64;
		
		[NativeDisableUnsafePtrRestriction]
		[ReadOnly] public char* DataPtr;
		[WriteOnly] public NativeReference<JsonOperationResult> Result;
		[ReadOnly] public int Length;
		
		[ReadOnly] public NativeArray<RuntimeJsonSchemaNode>.ReadOnly Nodes;
		[ReadOnly] public NativeArray<RuntimeJsonSchemaProperty>.ReadOnly Properties;
		[ReadOnly] public bool CanBeEmpty;
		
		private int _index;
		private int _depth;

		public void Execute()
		{
			SkipWhitespaces();
			
			// Bail out early if empty string is a valid JSON
			if (CanBeEmpty && (uint)_index >= (uint)Length)
			{
				Result.Value = JsonOperationResult.Succeeded;
				return;
			}
			
			// Or throw an error if it should not be empty
			if ((uint)_index >= (uint)Length)
			{
				JsonOperationResult.EmptyStream(_index, out *Result.GetUnsafePtrWithoutChecks());
				return;
			}

			// We allow any starting data for structure validation
			if (ParseNode(Nodes.Length - 1) == false)
				return;
			
			SkipWhitespaces();

			if (_index == Length)
				return;
			
			JsonOperationResult.TrailingGarbage(_index, out *Result.GetUnsafePtrWithoutChecks());
		}
		
		private bool ParseNode(int nodeIndex)
		{
			_depth++;

			// Bail out early if we reached high JSON scope depth
			if (_depth >= ScopeDepthLimit)
			{
				JsonOperationResult.ScopeDepthLimitExceeded(_index, ScopeDepthLimit, out *Result.GetUnsafePtrWithoutChecks());
				_depth--;
				return false;
			}
			
			SkipWhitespaces();
			
			// Invalidate if we hit end of span
			if (_index >= Length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingValue(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}
			
			var c = DataPtr[_index];
			
			var result = c switch
			{
				'{' => ParseObject(nodeIndex),
				'[' => ParseArray(nodeIndex),
				'\"' => ParseString(nodeIndex),
				'n' => ParseNull(nodeIndex),
				't' or 'f' => ParseBoolean(nodeIndex),
				'-' => ParseNegativeNumber(nodeIndex),
				>= '0' and <= '9' => ParsePositiveNumber(nodeIndex),
				_ => ReturnInvalid()
			};
			
			_depth--;

			return result;
		}

		private bool ParseObject(int nodeIndex)
		{
			ref readonly var node = ref GetNode(nodeIndex);

			if (node.Type != JsonSchemaType.Object)
				return ValueMissMatch(node.Type);

			// Skip opening bracket
			_index++;
			SkipWhitespaces();

			if (_index >= Length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingObject(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}
			
			// Empty object
			if (DataPtr[_index] == '}')
			{
				if (node.RequiredPropertiesCount > 0)
				{
					JsonOperationResult.MissingRequiredFields(_index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				_index++;
				return true;
			}
			
			var requiredLeft = node.RequiredPropertiesCount;
			var optionalLeft = node.OptionalPropertiesCount;
			
			if (requiredLeft + optionalLeft > 0)
			{
				var elementSize = UnsafeUtility.SizeOf<RuntimeJsonSchemaProperty>();
				var size = elementSize * (requiredLeft + optionalLeft);
				var alignment = UnsafeUtility.AlignOf<RuntimeJsonSchemaProperty>();
				var propertiesPtr = (RuntimeJsonSchemaProperty*)UnsafeUtility.Malloc(size, alignment, Allocator.Temp);

				var srcPtr = (RuntimeJsonSchemaProperty*)Properties.GetUnsafeReadOnlyPtr();

				if (requiredLeft > 0)
					UnsafeUtility.MemCpy(propertiesPtr, srcPtr + node.PropertiesStartIndex,
						elementSize * requiredLeft);
				
				if (optionalLeft > 0)
					UnsafeUtility.MemCpy(propertiesPtr + requiredLeft, srcPtr + node.PropertiesStartIndex + node.RequiredPropertiesCount,
						elementSize * optionalLeft);

				var result = ValidateObjectProperties(propertiesPtr, node);
				
				UnsafeUtility.Free(propertiesPtr, Allocator.Temp);

				return result;
			}

			if (node.AllowAdditionalProperties)
				return SkipObjectProperties();
			
			JsonOperationResult.InvalidObjectSchema(_index, out *Result.GetUnsafePtrWithoutChecks());
			return false;
		}

		private bool ValidateObjectProperties(RuntimeJsonSchemaProperty* propertiesPtr,
			in RuntimeJsonSchemaNode node)
		{
			var requiredLeft = node.RequiredPropertiesCount;
			var optionalLeft = node.OptionalPropertiesCount;

			var optionalPropertiesPtr = propertiesPtr + requiredLeft;

			while (true)
			{
				SkipWhitespaces();

				if (_index >= Length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingKey(_index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				if (DataPtr[_index] != '\"')
				{
					JsonOperationResult.ExpectedObjectKey(_index, DataPtr[_index], out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				if (ExtractKey(out var range) == false)
					return false;
				
				var hash = StringUtils.CalculateFNV1aHash(new ReadOnlySpan<char>(DataPtr + range.start, range.length));
				var childNodeIndex = -1;

				for (var i = requiredLeft - 1; i >= 0; i--)
				{
					ref readonly var property = ref propertiesPtr[i];
					
					if (property.Equals(hash) == false)
						continue;

					childNodeIndex = property.NodeIndex;
					
					// Swap and pop
					propertiesPtr[i] = propertiesPtr[--requiredLeft];
					break;
				}

				if (childNodeIndex == -1)
				{
					for (var i = optionalLeft - 1; i >= 0; i--)
					{
						ref readonly var property = ref optionalPropertiesPtr[i];
						
						if (property.Equals(hash) == false)
							continue;

						childNodeIndex = property.NodeIndex;
						
						// Swap and pop
						optionalPropertiesPtr[i] = optionalPropertiesPtr[--optionalLeft];
						break;
					}
				}

				if (childNodeIndex == -1 && node.AllowAdditionalProperties == false)
				{
					JsonOperationResult.InvalidObjectSchema(_index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}
				
				SkipWhitespaces();

				if (_index >= Length || DataPtr[_index] != ':')
				{
					JsonOperationResult.ExpectedColon(_index, DataPtr[_index], out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				_index++;

				if (childNodeIndex == -1)
				{
					if (SkipValue() == false)
						return false;
				}
				else if (ParseNode(childNodeIndex) == false)
					return false;
				
				SkipWhitespaces();

				if (_index >= Length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingObject(_index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}
				
				switch (DataPtr[_index])
				{
					// End of object - valid
					case '}':
						_index++;

						if (requiredLeft == 0)
							return true;
						
						JsonOperationResult.MissingRequiredFields(_index, out *Result.GetUnsafePtrWithoutChecks());
						return false;
					// Comma - look further to the next child of an object
					case ',':
						_index++;
						break;
					// Anything else - invalid
					default:
						JsonOperationResult.InvalidObjectContinuation(_index, DataPtr[_index], out *Result.GetUnsafePtrWithoutChecks());
						return false;
				}
			}
		}

		private bool ExtractKey(out RangeInt range)
		{
			// Skip opening quote
			range = new RangeInt(++_index, 0);

			if (_index >= Length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingKey(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			var c = DataPtr[_index];

			if (ParsingUtils.IsAsciiLetter(c) == false && c != '_')
			{
				JsonOperationResult.InvalidValueToken(_index, c, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			_index++;

			while (_index < Length)
			{
				c = DataPtr[_index];

				if (ParsingUtils.IsAsciiDigit(c) || ParsingUtils.IsAsciiLetter(c) || c == '_')
				{
					_index++;
					continue;
				}

				if (c != '\"')
				{
					JsonOperationResult.InvalidValueToken(_index, c, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				range.length = _index - range.start;
				_index++; // Skip closing quote
				return true;
			}

			JsonOperationResult.UnexpectedEndWhileParsingKey(_index, out *Result.GetUnsafePtrWithoutChecks());
			return false;
		}
		
		private bool ParseArray(int nodeIndex)
		{
			ref readonly var node = ref GetNode(nodeIndex);

			if (node.Type != JsonSchemaType.Array)
				return ValueMissMatch(node.Type);

			// Skip opening bracket '['
			_index++;
			
			SkipWhitespaces();

			if (_index >= Length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingArray(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			// Empty array is valid input.
			if (DataPtr[_index] == ']')
			{
				_index++;
				return true;
			}

			var elementNodeIndex = node.ArrayElementSchemaIndex;

			// For now, it is impossible to validate uniqueness of the elements.
			// Throw an explicit error to indicate that to a developer.
			if (node.EnforceUniqueElements)
			{
				JsonOperationResult.UnsupportedOperation(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			while (true)
			{
				if (ParseNode(elementNodeIndex) == false)
					return false;
				
				SkipWhitespaces();
				
				// Out of bounds - invalid
				if (_index >= Length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingElement(_index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				switch (DataPtr[_index])
				{
					// End of array - valid
					case ']':
						_index++;
						return true;
					// Comma - look further to the next entry of an array
					case ',':
						_index++;
						break;
					default:
						JsonOperationResult.InvalidArrayContinuation(_index, DataPtr[_index], out *Result.GetUnsafePtrWithoutChecks());
						return false;
				}
			}
		}

		private bool ValueMissMatch(JsonSchemaType nodeType)
		{
			switch (nodeType)
			{
				case JsonSchemaType.Null:
					JsonOperationResult.ValueIsNotANull(_index, out *Result.GetUnsafePtrWithoutChecks());
					break;
				case JsonSchemaType.Object:
					JsonOperationResult.ValueIsNotAnObject(_index, out *Result.GetUnsafePtrWithoutChecks());
					break;
				case JsonSchemaType.Array:
					JsonOperationResult.ValueIsNotAnArray(_index, out *Result.GetUnsafePtrWithoutChecks());
					break;
				case JsonSchemaType.String:
					JsonOperationResult.ValueIsNotAString(_index, out *Result.GetUnsafePtrWithoutChecks());
					break;
				case JsonSchemaType.Number:
					JsonOperationResult.ValueIsNotANumber(_index, out *Result.GetUnsafePtrWithoutChecks());
					break;
				case JsonSchemaType.Boolean:
					JsonOperationResult.ValueIsNotABoolean(_index, out *Result.GetUnsafePtrWithoutChecks());
					break;
			}

			return false;
		}

		private bool ParseNegativeNumber(int nodeIndex)
		{
			ref readonly var node = ref GetNode(nodeIndex);

			if (node.Type != JsonSchemaType.Number)
				return ValueMissMatch(node.Type);
			
			// Skip minus sign
			_index++;
			
			if (_index >= Length)
			{
				JsonOperationResult.UnexpectedEndAfterMinus(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			RangeInt wholeRange;
			
			if (node.IsWholeNumber)
			{
				if (NumberParsingUtils.ParseWholeNumber(DataPtr, Length, ref _index,
					    ref *Result.GetUnsafePtrWithoutChecks(), out wholeRange) == false)
					return false;

				if (wholeRange.length > 19)
				{
					JsonOperationResult.WholeNumberOverflow(_index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				if (node.HasAnyBound == false)
					return true;
				
				var value = -NumberParsingUtils.ParseInt64(DataPtr, wholeRange);

				if (node.HasMinBound && value < node.MinLong)
				{
					JsonOperationResult.WholeNumberIsTooSmall(_index, node.MinLong, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				if (node.HasMaxBound && value > node.MaxLong)
				{
					JsonOperationResult.WholeNumberIsTooLarge(_index, node.MaxLong, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				return true;
			}

			if (NumberParsingUtils.ParseDecimalNumber(DataPtr, Length, ref _index, ref *Result.GetUnsafePtrWithoutChecks(),
				    out wholeRange, out var fractionRange, out var exponentRange) == false)
				return false;

			// Any value with exponent larger than 3 characters would result into an infinity
			// Minimal possible value is ~ -1.7976931348623157E+308
			if (exponentRange.length > 3)
			{
				JsonOperationResult.DecimalNumberOverflow(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			if (wholeRange.length <= 309 && (node.HasMinBound | node.HasMaxBound) == false)
				return true;
			
			// Whole numbers with more than 309 digits would inevitably lose precision
			// and overflow into double.NegativeInfinity
			var @double = wholeRange.length > 309
				? double.NegativeInfinity
				: -NumberParsingUtils.ParseFloat64(DataPtr, wholeRange, fractionRange, exponentRange);

			return ValidateDecimalRange(in node, @double);
		}

		private bool ParsePositiveNumber(int nodeIndex)
		{
			ref readonly var node = ref GetNode(nodeIndex);

			if (node.Type != JsonSchemaType.Number)
				return ValueMissMatch(node.Type);
			
			RangeInt wholeRange;
			
			if (node.IsWholeNumber)
			{
				if (NumberParsingUtils.ParseWholeNumber(DataPtr, Length, ref _index,
					    ref *Result.GetUnsafePtrWithoutChecks(), out wholeRange) == false)
					return false;

				if (wholeRange.length > 19)
				{
					JsonOperationResult.WholeNumberOverflow(_index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				if (node.HasAnyBound == false)
					return true;
				
				var value = NumberParsingUtils.ParseInt64(DataPtr, wholeRange);

				if (node.HasMinBound && value < node.MinLong)
				{
					JsonOperationResult.WholeNumberIsTooSmall(_index, node.MinLong, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				if (node.HasMaxBound && value > node.MaxLong)
				{
					JsonOperationResult.WholeNumberIsTooLarge(_index, node.MaxLong, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				return true;
			}
			
			if (NumberParsingUtils.ParseDecimalNumber(DataPtr, Length, ref _index, ref *Result.GetUnsafePtrWithoutChecks(),
				    out wholeRange, out var fractionRange, out var exponentRange) == false)
				return false;

			// Any value with exponent larger than 3 characters would result into an infinity
			// Maximal possible value is ~ 1.7976931348623157E+308
			if (exponentRange.length > 3)
			{
				JsonOperationResult.DecimalNumberOverflow(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			if (wholeRange.length <= 309 && (node.HasMinBound | node.HasMaxBound) == false)
				return true;
			
			// Whole numbers with more than 309 digits would inevitably lose precision
			// and overflow into double.PositiveInfinity
			var @double = wholeRange.length > 309
				? double.PositiveInfinity
				: NumberParsingUtils.ParseFloat64(DataPtr, wholeRange, fractionRange, exponentRange);

			return ValidateDecimalRange(in node, @double);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private bool ValidateDecimalRange(in RuntimeJsonSchemaNode node, double @double)
		{
			// Relative tolerance for a decimal value comparisons (14 decimal places of safety)
			const double RelativeTolerance = 1e-14;

			if (node.HasMinBound)
			{
				// Scale the epsilon based on the magnitude of the numbers being compared
				var margin = math.max(math.abs(@double), math.abs(node.MinDouble)) * RelativeTolerance;

				// Only fail if the parsed value is strictly smaller than the bound minus the margin
				if (@double < node.MinDouble - margin)
				{
					JsonOperationResult.DecimalNumberIsTooSmall(_index, node.MinDouble, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}
			}

			if (node.HasMaxBound)
			{
				// Scale the epsilon based on the magnitude of the numbers being compared
				var margin = math.max(math.abs(@double), math.abs(node.MaxDouble)) * RelativeTolerance;
				
				// Only fail if the parsed value is strictly larger than the bound plus the margin
				if (@double > node.MaxDouble + margin)
				{
					JsonOperationResult.DecimalNumberIsTooLarge(_index, node.MaxDouble, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}
			}

			return true;
		}
		
		private bool ParseString(int nodeIndex)
		{
			ref readonly var node = ref GetNode(nodeIndex);

			if (node.Type != JsonSchemaType.String)
				return ValueMissMatch(node.Type);

			var index = _index;

			if (SkipString() == false)
				return false;

			// If string can not be empty, it must be at least 3 characters wide, including two double quotes
			if (node.CanBeEmpty || _index - index > 2)
				return true;
				
			JsonOperationResult.StringIsEmpty(_index, out *Result.GetUnsafePtrWithoutChecks());
			return false;
		}
		
		private bool HandleEscapeCharacter()
		{
			// Skip '\\' character
			_index++;

			if ((uint)_index >= (uint)Length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingString(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			var c = DataPtr[_index];
			
			if (c is '\"' or '\\' or '/' or 'b' or 'f' or 'n' or 'r' or 't')
			{
				// Skip valid escape character
				_index++;
				return true;
			}

			if (c is 'u')
			{
				_index++;

				// We need to guarantee that 4 hex characters exist
				if (_index + 4 >= Length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingString(_index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				for (var i = 0; i < 4; i++)
				{
					c = DataPtr[_index + i];

					if (ParsingUtils.IsAsciiDigit(c) || ParsingUtils.IsAsciiHexLetter(c))
						continue;
					
					JsonOperationResult.InvalidUnicodeEscapeCharacter(_index + i, c, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				_index += 4;
				return true;
			}

			JsonOperationResult.InvalidEscapeCharacter(_index, DataPtr[_index], out *Result.GetUnsafePtrWithoutChecks());
			return false;
		}

		private bool ParseNull(int nodeIndex)
		{
			ref readonly var node = ref GetNode(nodeIndex);

			return node.Type == JsonSchemaType.Null ? SkipNull() : ValueMissMatch(node.Type);
		}
		
		private bool ParseBoolean(int nodeIndex)
		{
			ref readonly var node = ref GetNode(nodeIndex);

			return node.Type == JsonSchemaType.Boolean ? SkipBoolean() : ValueMissMatch(node.Type);
		}
		
		private void SkipWhitespaces()
		{	
			while (_index < Length)
			{
				var c = DataPtr[_index];

				if (c is ' ' or '\t' or '\r' or '\n')
				{
					_index++;
					continue;
				}

				break;
			}
		}

		#region Skip Values
		
		private bool SkipValue()
		{
			_depth++;

			if (_depth >= ScopeDepthLimit)
			{
				JsonOperationResult.ScopeDepthLimitExceeded(_index, ScopeDepthLimit, out *Result.GetUnsafePtrWithoutChecks());
				_depth--;
				return false;
			}
			
			SkipWhitespaces();

			if (_index >= Length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingValue(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			var c = DataPtr[_index];

			var result = c switch
			{
				'{' => SkipObject(),
				'[' => SkipArray(),
				'\"' => SkipString(),
				'n' => SkipNull(),
				't' or 'f' => SkipBoolean(),
				'-' => SkipNegativeNumber(),
				>= '0' and <= '9' => SkipNumber(),
				_ => ReturnInvalid()
			};

			_depth--;
			
			return result;
		}

		private bool SkipObject()
		{
			_index++; // Skip '{'
			SkipWhitespaces();

			// Invalidate if we hit end of stream
			if ((uint)_index >= (uint)Length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingObject(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			// Empty object
			if (DataPtr[_index] == '}')
			{
				_index++;
				return true;
			}

			return SkipObjectProperties();
		}

		private bool SkipObjectProperties()
		{
			while (true)
			{
				// Validate key:
				SkipWhitespaces();

				if ((uint)_index >= (uint)Length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingKey(_index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}
				
				if (DataPtr[_index] is not '\"')
				{
					JsonOperationResult.ExpectedObjectKey(_index, DataPtr[_index], out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				if (SkipString() == false)
					return false;

				// Validate colon:
				SkipWhitespaces();

				if ((uint)_index >= (uint)Length || DataPtr[_index] != ':')
				{
					JsonOperationResult.ExpectedColon(_index, DataPtr[_index], out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				_index++;
				
				// Validate value:
				if (SkipValue() == false)
					return false;

				// Validate comma or end of object:
				SkipWhitespaces();

				if ((uint)_index >= (uint)Length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingObject(_index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				switch (DataPtr[_index])
				{
					// End of object - valid
					case '}':
						_index++;
						return true;
					// Comma - look further to the next child of an object
					case ',':
						_index++;
						break;
					// Anything else - invalid
					default:
						JsonOperationResult.InvalidObjectContinuation(_index, DataPtr[_index], out *Result.GetUnsafePtrWithoutChecks());
						return false;
				}
			}
		}
		
		private bool SkipArray()
		{
			// Skip opening quote
			_index++;
			SkipWhitespaces();

			if (_index >= Length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingArray(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}
			
			if (DataPtr[_index] == ']')
			{
				_index++;
				return true;
			}

			while (true)
			{
				if (SkipValue() == false)
					return false;
				
				SkipWhitespaces();

				if (_index >= Length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingElement(_index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				switch (DataPtr[_index])
				{
					// End of array - valid
					case ']':
						_index++;
						return true;
					// Comma - look further to the next entry of an array
					case ',':
						_index++;
						break;
					default:
						JsonOperationResult.InvalidArrayContinuation(_index, DataPtr[_index], out *Result.GetUnsafePtrWithoutChecks());
						return false;
				}
			}
		}
		
		private bool SkipNegativeNumber()
		{
			_index++;

			if (_index < Length)
				return SkipNumber();
			
			JsonOperationResult.UnexpectedEndAfterMinus(_index, out *Result.GetUnsafePtrWithoutChecks());
			return false;
		}
		
		private bool SkipNumber()
		{
			// Integer part
			var c = DataPtr[_index];

			if (c == '0')
			{
				_index++;
				
				if (_index < Length && ParsingUtils.IsAsciiDigit(DataPtr[_index]))
				{
					JsonOperationResult.LeadingZero(_index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}
			}
			else if (c is >= '1' and <= '9')
			{
				_index++;
				while (_index < Length && ParsingUtils.IsAsciiDigit(DataPtr[_index]))
					_index++;
			}
			else
			{
				JsonOperationResult.InvalidIntegerPart(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}
			
			// Optional fraction part
			if (_index < Length && DataPtr[_index] == '.')
			{
				_index++;

				if ((uint)_index >= (uint)Length || ParsingUtils.IsAsciiDigit(DataPtr[_index]) == false)
				{
					JsonOperationResult.MissingFractionDigits(_index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				while (_index < Length && ParsingUtils.IsAsciiDigit(DataPtr[_index]))
					_index++;
			}
			
			// Optional exponent part
			if (_index < Length && DataPtr[_index] is 'e' or 'E')
			{
				_index++;

				if (_index < Length && DataPtr[_index] is '+' or '-')
					_index++;

				if ((uint)_index >= (uint)Length || ParsingUtils.IsAsciiDigit(DataPtr[_index]) == false)
				{
					JsonOperationResult.MissingExponentDigits(_index, out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				_index++;

				while (_index < Length && ParsingUtils.IsAsciiDigit(DataPtr[_index]))
					_index++;
			}
			
			return true;
		}
		
		private bool SkipString()
		{
			// Four '"' = 0x22 symbols packed inside a ulong
			const ulong QuotationMask = 0x0022_0022_0022_0022;
			// Four '\' = 0x5C symbols packed inside a ulong
			const ulong EscapeMask = 0x005C_005C_005C_005C;
			
			// SWAR magic constants for 16-bit lane zero-detection
			const ulong MagicLowBits  = 0x0001_0001_0001_0001;
			const ulong MagicHighBits = 0x8000_8000_8000_8000;
			
			// Skip '"' character
			_index++;

			// First, we will calculate the next 8-bit address where chunks start,
			// so we can traverse memory without alignment issues
			var currentAddress = (long)(DataPtr + _index);
			var bytesToBoundary = (int)((8 - (currentAddress & 7)) & 7);
			var charsToBoundary = math.min(bytesToBoundary >> 1, Length - _index);
			
			// Scalar loop to reach the 8-byte boundary safely
			for (var i = 0; i < charsToBoundary; i++)
			{
				var c = DataPtr[_index];
				
				if (c == '\"')
				{
					_index++;
					return true;
				}
				
				if (c == '\\')
				{
					if (HandleEscapeCharacter() == false)
						return false;
					
					continue;
				}

				// Consume any standard character
				_index++;
			}
			
			// Dividing by 4 as char is 2 bytes long
			var chunksLeft = (Length - _index) / 4;
			// Perfectly aligned 8 byte chunks
			var chunkPtr = (ulong*)(DataPtr + _index);
			
			while (chunksLeft > 0)
			{
				var chunk = *chunkPtr;

				// XOR with masks: Any matching 16-bit lane will become exactly 0x0000
				var quotationXor = chunk ^ QuotationMask;
				var escapeXor = chunk ^ EscapeMask;

				// SWAR Zero-Detection: Isolates the high-bit of any lane that is 0x0000
				var hasQuote  = (quotationXor - MagicLowBits) & ~quotationXor & MagicHighBits;
				var hasEscape = (escapeXor - MagicLowBits) & ~escapeXor & MagicHighBits;

				// Combine the results. If this is > 0, we found a match.
				var matchMask = hasQuote | hasEscape;

				if (matchMask != 0)
				{
					// A match exists! Use tzcnt (Trailing Zero Count) to find the exact bit index.
					// Burst intrinsically compiles this down to the native 'tzcnt' hardware instruction.
					var bitOffset = math.tzcnt(matchMask);
					var charOffset = bitOffset >> 4;

					_index += charOffset;

					var c = DataPtr[_index];
					
					// End of string is found
					if (c == '\"')
					{
						_index++;
						return true;
					}

					if (HandleEscapeCharacter() == false)
						return false;
					
					// We can't read chunked data if we hit an escape character, as we added 4 bytes
					// offset from 8 byte aligned memory. Rest of the string is passed towards fallback
					// scalar loop.
					break;
				}
				
				chunkPtr++;
				_index += 4;
				chunksLeft--;
			}
			
			// Fallback scalar loop
			var remainingChars = Length - _index;
			for (int i = 0; i < remainingChars; i++)
			{
				var c = DataPtr[_index];
				
				if (c == '"')
				{
					_index++;
					return true;
				}

				if (c == '\\')
				{
					if (HandleEscapeCharacter() == false)
						return false;
					
					continue;
				}

				// Consume any standard character
				_index++;
			}

			JsonOperationResult.UnexpectedEndWhileParsingString(_index, out *Result.GetUnsafePtrWithoutChecks());
			return false;
		}

		private bool SkipNull()
		{
			// 'n' = 0x6E, 'u' = 0x75, 'l' = 0x6C, 'l' = 0x6C stored as Little-Endian ulong
			const ulong NullMagic = 0x006C_006C_0075_006E;
			
			var remaining = Length - _index;

			if (remaining >= 4 && *(ulong*)(DataPtr + _index) == NullMagic)
			{
				_index += 4;
				return true;
			}

			JsonOperationResult.InvalidNullLiteral(_index, out *Result.GetUnsafePtrWithoutChecks());
			return false;
		}
		
		private bool SkipBoolean()
		{
			// 't' = 0x74, 'r' = 0x72, 'u' = 0x75, 'e' = 0x65 stored as Little-Endian ulong
			const ulong TrueMagic = 0x0065_0075_0072_0074;
			// 'f' = 0x66, 'a' = 0x61, 'l' = 0x6C, 's' = 0x73 stored as Little-Endian ulong
			const ulong FalsMagic = 0x0073_006C_0061_0066;
			
			var remaining = Length - _index;
			
			switch (remaining)
			{
				case >= 4 when *(ulong*)(DataPtr + _index) == TrueMagic:
					_index += 4;
					return true;
				case >= 5 when *(ulong*)(DataPtr + _index) == FalsMagic && DataPtr[_index + 4] == 'e':
					_index += 5;
					return true;
			}
			
			JsonOperationResult.InvalidBooleanLiteral(_index, out *Result.GetUnsafePtrWithoutChecks());
			return false;
		}
		
		#endregion
		
		private bool ReturnInvalid()
		{
			JsonOperationResult.InvalidValueToken(_index, DataPtr[_index], out *Result.GetUnsafePtrWithoutChecks());
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private ref readonly RuntimeJsonSchemaNode GetNode(int index)
		{
#if UNITY_6000_0_OR_NEWER
			return ref Nodes.UnsafeElementAt(index);
#else
			return ref *((RuntimeJsonSchemaNode*)Nodes.GetUnsafeReadOnlyPtr() + index);
#endif
		}
	}
}