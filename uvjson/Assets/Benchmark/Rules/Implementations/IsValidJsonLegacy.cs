using System;
using System.Runtime.InteropServices;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Validation.Implementations
{
	/// <summary>
	/// Zero allocation JSON Validator.
	/// </summary>
	[Serializable]
	public sealed class IsValidJsonLegacy : IJsonValidationRule
	{
		private const int ScopeDepthLimit = 64;
		
		[SerializeField] private bool allowEmpty = true;
		
		public bool Process(ReadOnlySpan<char> data, out JsonOperationResult result)
		{
			var context = new Context();
			
			SkipWhitespace(data, ref context);
			
			// Bail out early if empty string is a valid JSON
			if (allowEmpty && context.Index >= data.Length)
			{
				result = JsonOperationResult.Succeeded;
				return true;
			}

			// Or throw an error if it should not be empty
			if (context.Index >= data.Length)
			{
				JsonOperationResult.EmptyStream(context.Index, out result);
				return false;
			}

			// Bail out early if first character of JSON is not an object or array scope
			switch (data[context.Index])
			{
				case '{':
					if (ParseObject(data, ref context, out result) == false)
						return false;
					break;
				case '[':
					if (ParseArray(data, ref context, out result) == false)
						return false;
					break;
				default:
					JsonOperationResult.InvalidRootToken(context.Index, out result);
					return false;
			}
			
			SkipWhitespace(data, ref context);

			// Return true only if JSON length plus any paddings strictly equal to the span's length
			return context.Index == data.Length;
		}

		public override string ToString()
		{
			return "[LegacyJsonValidator]";
		}

		public static bool ParseValue(ReadOnlySpan<char> data, ref Context context, out JsonOperationResult result)
		{
			context.Depth++;
			
			// Bail out early if we reached high JSON scope depth
			if (context.Depth >= ScopeDepthLimit)
			{
				JsonOperationResult.ScopeDepthLimitExceeded(context.Index, ScopeDepthLimit, out result);
				return false;
			}

			SkipWhitespace(data, ref context);

			// Invalidate if we hit end of span
			if (context.Index >= data.Length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingValue(context.Index, out result);
				return false;
			}

			var c = data[context.Index];
			
			var parseResult = c switch
			{
				'{' => ParseObject(data, ref context, out result), // objects { }
				'[' => ParseArray(data, ref context, out result), // arrays [ ]
				'"' => SkipString(data, ref context, out result), // strings "str"
				't' or 'f' or 'n' => SkipLiteral(data, ref context, out result), // true, false, null
				'-' or (>= '0' and <= '9') => SkipNumber(data, ref context, out result), // numbers
				_ => ReturnInvalid(data, ref context, out result)
			};

			context.Depth--;
			
			return parseResult;

			static bool ReturnInvalid(ReadOnlySpan<char> data, ref Context context, out JsonOperationResult result)
			{
				JsonOperationResult.InvalidValueToken(context.Index, data[context.Index], out result);
				return false;
			}
		}

		public static bool ParseObject(ReadOnlySpan<char> data, ref Context context, out JsonOperationResult result)
		{
			context.Index++; // Skip '{'
			SkipWhitespace(data, ref context);

			// Invalidate if we hit end of span
			if (context.Index >= data.Length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingObject(context.Index, out result);
				return false;
			}

			// Empty object
			if (data[context.Index] == '}')
			{
				result = default;
				context.Index++;
				return true;
			}

			while (true)
			{
				// Validate key:
				SkipWhitespace(data, ref context);

				if (context.Index >= data.Length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingKey(context.Index, out result);
					return false;
				}
				
				if (data[context.Index] is not '\"')
				{
					JsonOperationResult.ExpectedObjectKey(context.Index, data[context.Index], out result);
					return false;
				}

				if (SkipString(data, ref context, out result) == false)
					return false;

				// Validate colon:
				SkipWhitespace(data, ref context);

				if (context.Index >= data.Length || data[context.Index] != ':')
				{
					JsonOperationResult.ExpectedColon(context.Index, data[context.Index], out result);
					return false;
				}

				context.Index++;
				
				// Validate value:
				if (ParseValue(data, ref context, out result) == false)
					return false;

				// Validate comma or end of object:
				SkipWhitespace(data, ref context);

				if (context.Index >= data.Length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingValue(context.Index, out result);
					return false;
				}

				switch (data[context.Index])
				{
					// End of object - valid
					case '}':
						context.Index++;
						return true;
					// Comma - look further to the next child of an object
					case ',':
						context.Index++;
						break;
					// Anything else - invalid
					default:
						JsonOperationResult.InvalidObjectContinuation(context.Index, data[context.Index], out result);
						return false;
				}
			}
		}

		public static bool ParseArray(ReadOnlySpan<char> data, ref Context context, out JsonOperationResult result)
		{
			context.Index++; // Skip '['
			SkipWhitespace(data, ref context);

			// Out of bounds - invalid
			if (context.Index >= data.Length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingArray(context.Index, out result);
				return false;
			}

			// Empty array
			if (data[context.Index] == ']')
			{
				result = default;
				context.Index++;
				return true;
			}

			while (true)
			{
				if (ParseValue(data, ref context, out result) == false)
					return false;
				
				SkipWhitespace(data, ref context);
				
				// Out of bounds - invalid
				if (context.Index >= data.Length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingElement(context.Index, out result);
					return false;
				}

				switch (data[context.Index])
				{
					// End of array - valid
					case ']':
						context.Index++;
						return true;
					// Comma - look further to the next entry of an array
					case ',':
						context.Index++;
						break;
					default:
						JsonOperationResult.InvalidArrayContinuation(context.Index, data[context.Index], out result);
						return false;
				}
			}
		}
		
		public static bool SkipString(ReadOnlySpan<char> data, ref Context context, out JsonOperationResult result)
		{
			var i = context.Index;
			i++; // Skip opening quote ( -> " <- MyString" )

			while (i < data.Length)
			{
				var c = data[i];

				if (c == '"')
				{
					result = default;
					context.Index = ++i;
					return true;
				}

				// Handle escape character
				if (c == '\\')
				{
					i++;

					if (i >= data.Length)
					{
						JsonOperationResult.UnexpectedEndWhileParsingString(i, out result);
						return false;
					}
					
					if (data[i] is not ('"' or '\\' or '/' or 'b' or 'f' or 'n' or 'r' or 't' or 'u'))
					{
						JsonOperationResult.InvalidEscapeCharacter(i, data[i], out result);
						return false;
					}
				}

				i++;
			}

			// Reached the end of the span without finding a closing quote
			JsonOperationResult.UnexpectedEndWhileParsingString(i, out result);
			return false;
		}

		public static bool SkipLiteral(ReadOnlySpan<char> data, ref Context context, out JsonOperationResult result)
		{
			var subSpan = data[context.Index..];
			
			if (subSpan.StartsWith("true") ||
			    subSpan.StartsWith("null"))
			{
				result = JsonOperationResult.Succeeded;
				context.Index += 4;
				return true;
			}

			if (subSpan.StartsWith("false"))
			{
				result = JsonOperationResult.Succeeded;
				context.Index += 5;
				return true;
			}

			JsonOperationResult.InvalidLiteral(context.Index, out result);
			return false;
		}

		public static bool SkipNumber(ReadOnlySpan<char> data, ref Context context, out JsonOperationResult result)
		{
			int i = context.Index;

			if (i < data.Length && data[i] == '-')
				i++;

			if (i >= data.Length)
			{
				JsonOperationResult.UnexpectedEndAfterMinus(i, out result);
				return false;
			}

			// Integer part
			var c = data[i];

			if (c == '0')
			{
				i++;
				
				if (i < data.Length && ParsingUtils.IsAsciiDigit(data[i]))
				{
					JsonOperationResult.LeadingZero(i, out result);
					return false;
				}
			}
			else if (c is >= '1' and <= '9')
			{
				i++;
				while (i < data.Length && ParsingUtils.IsAsciiDigit(data[i]))
					i++;
			}
			else
			{
				JsonOperationResult.InvalidIntegerPart(i, out result);
				return false;
			}
			
			// Optional fraction part
			if (i < data.Length && data[i] == '.')
			{
				i++;

				if (i >= data.Length || ParsingUtils.IsAsciiDigit(data[i]) == false)
				{
					JsonOperationResult.MissingFractionDigits(i, out result);
					return false;
				}

				while (i < data.Length && ParsingUtils.IsAsciiDigit(data[i]))
					i++;
			}
			
			// Optional exponent part
			if (i < data.Length && data[i] is 'e' or 'E')
			{
				i++;
				
				if (i < data.Length && data[i] is '+' or '-')
					i++;

				if (i >= data.Length || ParsingUtils.IsAsciiDigit(data[i]) == false)
				{
					JsonOperationResult.MissingExponentDigits(i, out result);
					return false;
				}

				while (i < data.Length && ParsingUtils.IsAsciiDigit(data[i]))
					i++;
			}
			
			result = default;
			context.Index = i;
			return true;
		}
		
		public static void SkipWhitespace(ReadOnlySpan<char> data, ref Context context)
		{
			var i = context.Index;
			
			while (i < data.Length)
			{
				var c = data[i];

				if (c is ' ' or '\t' or '\r' or '\n')
				{
					i++;
					continue;
				}

				break;
			}
			
			context.Index = i;
		}
		
		[StructLayout(LayoutKind.Sequential)]
		public struct Context
		{
			public int Depth;
			public int Index;
		}
	}
}
