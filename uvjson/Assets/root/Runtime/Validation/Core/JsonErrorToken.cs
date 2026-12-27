using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Saesentsessis.Json.Schema.Validation.Core.Validators;
using Unity.Collections;

namespace Saesentsessis.Json.Schema.Validation.Core
{
	/// <summary>
	/// The token an error is about. The validators and the schema compiler only report where they stopped; this finds the
	/// token around that place once, after a failure, so it costs valid input nothing and is the same for all of them.
	/// </summary>
	/// <remarks>
	/// It relies on everything before the error being valid: walking back from inside a string, the nearest quote that
	/// isn't escaped opens it, and a number or literal starts after a structural character, whitespace or a string.
	/// </remarks>
	internal static unsafe class JsonErrorToken<TUnits> where TUnits : unmanaged, ICodeUnits
	{
		/// <summary>Units of a token shown in a message.</summary>
		private const int ShownUnits = 64;

		/// <summary>
		/// And the bytes they can take, dots included. A message has room for 509: 125 for its fixed text (the type of the
		/// message table), up to 96 for values such as limits, these 256, and 26 for the position and the separator.
		/// </summary>
		internal const int ShownBytes = 256;

		/// <summary>
		/// Sets <see cref="JsonOperationResult.TokenLength"/> and <see cref="JsonOperationResult.TokenStart"/> of a failure.
		/// Errors reported just after their token (a number outside its limits, an empty string, an undeclared key) move to
		/// its start.
		/// </summary>
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static void Locate(byte* data, int length, JsonOperationResult* result, bool isSchemaText = false)
		{
			var index = result->CharacterIndex;

			if (result->IsResourceError || (uint)index > (uint)length)
				return;

			var first = default(TUnits).ByteOrderMarkUnits(data, length);
			var start = index;

			switch (result->ErrorCode)
			{
				case JsonOperationError.EmptyStream:
					return;

				// At the end of the object: some are reported after its bracket
				case JsonOperationError.MissingRequiredFields:
					if (index > first && default(TUnits).Load(data, index - 1) == '}')
						*result = result->WithToken(index - 1, index - 1, 0);
					return;

				// The name between the brackets, with its length
				case JsonOperationError.FoundUnresolvedReference:
				case JsonOperationError.DuplicateAnchorDeclaration:
					*result = result->WithToken(index, index, Saturate((int)(uint)result->ErrorMetadata));
					return;

				// Reported with the way back to the opening quote, if the end came inside the key
				case JsonOperationError.UnexpectedEndWhileParsingKey:
					start = result->TokenStart;
					break;

				case JsonOperationError.UnexpectedEndWhileParsingString:
				case JsonOperationError.InvalidEscapeCharacter:
				case JsonOperationError.InvalidUnicodeEscapeCharacter:
				case JsonOperationError.UnescapedControlCharacter:
				case JsonOperationError.InvalidUtf8Sequence:
				case JsonOperationError.LoneSurrogate:
				case JsonOperationError.LoneSurrogateEscape:
					start = OpeningQuote(data, index, first);
					break;

				case JsonOperationError.StringIsEmpty:
					start = index = index - 2;
					break;

				case JsonOperationError.UndeclaredObjectKey:
					// After the key, or at an object's first key
					if (index > first && default(TUnits).Load(data, index - 1) == '"')
						start = index = OpeningQuote(data, index - 1, first);
					break;

				case JsonOperationError.WholeNumberIsTooSmall:
				case JsonOperationError.WholeNumberIsTooLarge:
				case JsonOperationError.WholeNumberIsOutOfBounds:
				case JsonOperationError.UnsignedNumberIsTooSmall:
				case JsonOperationError.UnsignedNumberIsTooLarge:
				case JsonOperationError.DecimalNumberIsOutOfBounds:
				case JsonOperationError.DecimalNumberIsTooSmall:
				case JsonOperationError.DecimalNumberIsTooLarge:
					start = index = ScalarStart(data, index, first, isSchemaText);
					break;

				// Reported where the missing part should be
				case JsonOperationError.UnexpectedEndAfterMinus:
				case JsonOperationError.LeadingZero:
				case JsonOperationError.InvalidIntegerPart:
				case JsonOperationError.MissingFractionDigits:
				case JsonOperationError.MissingExponentDigits:
				case JsonOperationError.InvalidExponentPart:
				// Reported after the '#'
				case JsonOperationError.InvalidDeclaration:
				case JsonOperationError.InvalidOptionalDeclaration:
					start = ScalarStart(data, index, first, isSchemaText);
					break;

				default:
					// What follows a valid start: the 'x' of "12x"
					if (index < length && IsScalar(default(TUnits).Load(data, index), isSchemaText))
						start = ScalarStart(data, index, first, isSchemaText);

					// The validators stop after the digits, and find no comma there. Only a schema can ask for a whole number
					if (isSchemaText == false && start < index && IsFractionOfWholeNumber(data, length, start, index))
					{
						index = start;
						JsonOperationResult.ExpectedWholeNumber(index, out *result);
					}
					break;
			}

			var end = TokenEnd(data, length - start > ushort.MaxValue ? start + ushort.MaxValue : length, start, isSchemaText);

			*result = result->WithToken(index, start, end - start);
		}

		/// <summary>The end of the token at <paramref name="start"/>, or <paramref name="start"/> if none is there.</summary>
		public static int TokenEnd(byte* data, int length, int start, bool isSchemaText)
		{
			var units = default(TUnits);

			if ((uint)start >= (uint)length)
				return start;

			var c = units.Load(data, start);
			var end = start + 1;

			if (c == '"')
			{
				for (; end < length; end++)
				{
					c = units.Load(data, end);

					if (c == '"')
						return end + 1;

					if (c == '\\')
						end++;
				}

				return end < length ? end : length;
			}

			// The limits of a declaration, brackets included
			if (isSchemaText && c == '(')
			{
				while (end < length && units.Load(data, end - 1) != ')')
					end++;

				return end;
			}

			if (IsWhitespace(c))
				return start;

			if (IsScalar(c, isSchemaText))
			{
				while (end < length && IsScalar(units.Load(data, end), isSchemaText))
					end++;
			}

			return end;
		}

		/// <summary>
		/// Adds the units of a token from <paramref name="start"/> to <paramref name="end"/> to a message: up to
		/// <see cref="ShownUnits"/> of them, around <paramref name="index"/>. Control characters are escaped, and what is no
		/// valid text is shown by its value.
		/// </summary>
		public static void Append(ref FixedString512Bytes text, byte* data, int start, int end, int index)
		{
			// The longest character, "\\u0000", and the dots
			const int reserve = 6 + 3;

			var textEnd = text.Length + ShownBytes;
			var i = start;

			if (end - start > ShownUnits && index - start > ShownUnits / 2)
			{
				i = index - ShownUnits / 2;

				if (i > end - ShownUnits)
					i = end - ShownUnits;

				while (i < index && IsInsideCharacter(default(TUnits).Load(data, i)))
					i++;

				AppendDots(ref text);
			}

			var shownEnd = end - i > ShownUnits ? i + ShownUnits : end;

			while (i < shownEnd)
			{
				if (text.Length + reserve > textEnd)
					break;

				i += AppendCharacter(ref text, data, i, end);
			}

			if (i < end)
				AppendDots(ref text);
		}

		/// <summary>Adds the character at <paramref name="index"/>, and returns its length in units.</summary>
		public static int AppendCharacter(ref FixedString512Bytes text, byte* data, int index, int end)
		{
			var codePoint = Decode(data, index, end, out var count);

			if (codePoint < 0)
			{
				var isByte = default(TUnits).BytesPerUnit == 1;
				AppendEscape(ref text, isByte ? 'x' : 'u', default(TUnits).Load(data, index), isByte ? 2 : 4);
			}
			else if (codePoint == '\n' || codePoint == '\r' || codePoint == '\t')
			{
				text.Add((byte)'\\');
				text.Add((byte)(codePoint == '\n' ? 'n' : codePoint == '\r' ? 'r' : 't'));
			}
			else if (codePoint < 0x20 || (uint)(codePoint - 0x7F) <= 0x9F - 0x7F)
				AppendEscape(ref text, 'u', codePoint, 4);
			else
				text.Append(new Unicode.Rune(codePoint));

			return count;
		}

		/// <summary>Adds the code of the character at <paramref name="index"/>: "U+0416", or "0xFF" for a byte that is no text.</summary>
		public static void AppendCode(ref FixedString512Bytes text, byte* data, int index, int end)
		{
			var codePoint = Decode(data, index, end, out _);

			if (codePoint < 0 && default(TUnits).BytesPerUnit == 1)
			{
				text.Add((byte)'0');
				text.Add((byte)'x');
				JsonOperationResult.AppendHex(ref text, (ulong)default(TUnits).Load(data, index), 2);
				return;
			}

			// An unpaired surrogate has a code too
			if (codePoint < 0)
				codePoint = default(TUnits).Load(data, index);

			text.Add((byte)'U');
			text.Add((byte)'+');
			JsonOperationResult.AppendHex(ref text, (ulong)codePoint, codePoint > 0xFFFFF ? 6 : codePoint > 0xFFFF ? 5 : 4);
		}

		// The code point at the index and its units, or -1 and one unit if there is none
		private static int Decode(byte* data, int index, int end, out int count)
		{
			var units = default(TUnits);
			var c = units.Load(data, index);

			count = 1;

			if (c < 0x80)
				return c;

			if (units.BytesPerUnit == 2)
			{
				if ((uint)(c - 0xD800) >= 0x800u)
					return c;

				var low = index + 1 < end ? units.Load(data, index + 1) : 0;

				if (c >= 0xDC00 || (uint)(low - 0xDC00) >= 0x400u)
					return -1;

				count = 2;
				return 0x10000 + ((c - 0xD800) << 10) + (low - 0xDC00);
			}

			// One character at a time, so that only the ill-formed ones have no code point
			JsonOperationResult ignored;
			var length = c >= 0xF0 ? 4 : c >= 0xE0 ? 3 : 2;

			if (length > end - index || units.SkipMultiUnit(data, index + length, index, &ignored) != index + length)
				return -1;

			var codePoint = c & (0x7F >> length);

			for (var k = 1; k < length; k++)
				codePoint = (codePoint << 6) | (units.Load(data, index + k) & 0x3F);

			count = length;
			return codePoint;
		}

		private static void AppendEscape(ref FixedString512Bytes text, char kind, int value, int digits)
		{
			text.Add((byte)'\\');
			text.Add((byte)kind);
			JsonOperationResult.AppendHex(ref text, (ulong)value, digits);
		}

		private static void AppendDots(ref FixedString512Bytes text)
		{
			text.Add((byte)'.');
			text.Add((byte)'.');
			text.Add((byte)'.');
		}

		// The nearest quote before the index that isn't escaped
		private static int OpeningQuote(byte* data, int index, int first)
		{
			var units = default(TUnits);

			for (var i = index - 1; i >= first; i--)
			{
				if (units.Load(data, i) != '"')
					continue;

				var backslashes = 0;

				while (i - backslashes > first && units.Load(data, i - backslashes - 1) == '\\')
					backslashes++;

				if ((backslashes & 1) == 0)
					return i;

				i -= backslashes;
			}

			return index;
		}

		private static int ScalarStart(byte* data, int index, int first, bool isSchemaText)
		{
			while (index > first && IsScalar(default(TUnits).Load(data, index - 1), isSchemaText))
				index--;

			return index;
		}

		// "5" before the index and ".0" or "e2" at it
		private static bool IsFractionOfWholeNumber(byte* data, int length, int start, int index)
		{
			var units = default(TUnits);

			if (index >= length || (units.Load(data, index) != '.' && (units.Load(data, index) | 0x20) != 'e'))
				return false;

			var digit = units.Load(data, start) == '-' ? start + 1 : start;

			if (digit == index)
				return false;

			while (digit < index && JsonScanner<TUnits>.IsDigit(units.Load(data, digit)))
				digit++;

			return digit == index;
		}

		// Part of a number, a literal, a declaration or of anything else that is no string
		private static bool IsScalar(int c, bool isSchemaText)
		{
			if (IsWhitespace(c) || c == '"' || c == ',' || c == ':' || c == '[' || c == ']' || c == '{' || c == '}')
				return false;

			return isSchemaText == false || (c != '(' && c != ')');
		}

		private static bool IsWhitespace(int c) => c == ' ' || c == '\n' || c == '\r' || c == '\t';

		private static bool IsInsideCharacter(int c)
		{
			return default(TUnits).BytesPerUnit == 1 ? (c & 0xC0) == 0x80 : (uint)(c - 0xDC00) < 0x400u;
		}

		private static int Saturate(int length) => length < ushort.MaxValue ? length : ushort.MaxValue;
	}
}
