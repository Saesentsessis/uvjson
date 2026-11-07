using Saesentsessis.Json.Schema.Utils;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Saesentsessis.Json.Schema.Jobs
{
	// ToDo: refactor this job from recursive validator to a stack based one.
	
	[BurstCompile(DisableSafetyChecks = true)]
	public unsafe partial struct ValidateJsonJob : IJob
	{
		private const int ScopeDepthLimit = 64;

		[NativeDisableUnsafePtrRestriction]
		[ReadOnly] public char* DataPtr;
		[WriteOnly] public NativeReference<JsonOperationResult> Result;
		[ReadOnly] public int Length;
		[ReadOnly] public bool CanBeEmpty;
		
		private int _depth;
		private int _index;
		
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
			
			// Bail out early if first character of JSON is not an object or array scope
			switch (DataPtr[_index])
			{
				case '{':
					if (ParseObject() == false)
						return;
					break;
				case '[':
					if (ParseArray() == false)
						return;
					break;
				default:
					JsonOperationResult.InvalidRootToken(_index, out *Result.GetUnsafePtrWithoutChecks());
					return;
			}
			
			SkipWhitespaces();
			
			// Return true only if JSON length plus any paddings strictly equal to the stream length
			if (_index == Length)
				return;
			
			JsonOperationResult.TrailingGarbage(_index, out *Result.GetUnsafePtrWithoutChecks());
		}
		
		private bool ParseValue()
		{
			_depth++;
			
			// Bail out early if we reached high JSON scope depth
			if (_depth >= ScopeDepthLimit)
			{
				JsonOperationResult.ScopeDepthLimitExceeded(_index, ScopeDepthLimit, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			SkipWhitespaces();

			// Invalidate if we hit end of stream
			if ((uint)_index >= (uint)Length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingValue(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			var c = DataPtr[_index];
			
			var result = c switch
			{
				'{' => ParseObject(), // objects { }
				'[' => ParseArray(), // arrays [ ]
				'"' => SkipString(), // strings "str"
				't' or 'f' or 'n' => SkipLiteral(), // true, false, null
				'-' or (>= '0' and <= '9') => SkipNumber(), // numbers
				_ => ReturnInvalid()
			};

			_depth--;
			
			return result;
		}
		
		private bool ParseObject()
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

				if ((uint)_index >= (uint)Length)
				{
					JsonOperationResult.ExpectedColon(_index, '\0', out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}
				
				if (DataPtr[_index] != ':')
				{
					JsonOperationResult.ExpectedColon(_index, DataPtr[_index], out *Result.GetUnsafePtrWithoutChecks());
					return false;
				}

				_index++;
				
				// Validate value:
				if (ParseValue() == false)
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
		
		private bool ParseArray()
		{
			_index++; // Skip '['
			SkipWhitespaces();

			// Out of bounds - invalid
			if ((uint)_index >= (uint)Length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingArray(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

			// Empty array
			if (DataPtr[_index] == ']')
			{
				_index++;
				return true;
			}

			while (true)
			{
				if (ParseValue() == false)
					return false;
				
				SkipWhitespaces();
				
				// Out of bounds - invalid
				if ((uint)_index >= (uint)Length)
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
		
		private bool SkipString()
		{
			_index++; // Skip opening quote ( -> " <- MyString" )

			while (_index < Length)
			{
				var c = DataPtr[_index];

				if (c == '\"')
				{
					_index++;
					return true;
				}

				// Handle escape character
				if (c == '\\')
				{
					if (HandleEscapeCharacter() == false)
						return false;
					
					continue;
				}

				// Consume any standard character
				_index++;
			}

			// Reached the end of the stream without finding a closing quote
			JsonOperationResult.UnexpectedEndWhileParsingString(_index, out *Result.GetUnsafePtrWithoutChecks());
			return false;
		}

		private bool SkipNumber()
		{
			if (DataPtr[_index] == '-')
				_index++;

			if ((uint)_index >= (uint)Length)
			{
				JsonOperationResult.UnexpectedEndAfterMinus(_index, out *Result.GetUnsafePtrWithoutChecks());
				return false;
			}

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

		private bool SkipLiteral()
		{
			var remaining = Length - _index;

			switch (remaining)
			{
				// True value
				case >= 4 when DataPtr[_index] == 't' && DataPtr[_index + 1] == 'r' && DataPtr[_index + 2] == 'u' && DataPtr[_index + 3] == 'e':
				// Null value
				case >= 4 when DataPtr[_index] == 'n' && DataPtr[_index + 1] == 'u' && DataPtr[_index + 2] == 'l' && DataPtr[_index + 3] == 'l':
					_index += 4;
					return true;
				// False value
				case >= 5 when DataPtr[_index] == 'f' && DataPtr[_index + 1] == 'a' && DataPtr[_index + 2] == 'l' && DataPtr[_index + 3] == 's' && DataPtr[_index + 4] == 'e':
					_index += 5;
					return true;
			}

			JsonOperationResult.InvalidLiteral(_index, out *Result.GetUnsafePtrWithoutChecks());
			return false;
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
		
		private bool ReturnInvalid()
		{
			JsonOperationResult.InvalidValueToken(_index, DataPtr[_index], out *Result.GetUnsafePtrWithoutChecks());
			return false;
		}
	}
}