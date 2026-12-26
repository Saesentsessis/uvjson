using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Unity.Burst.CompilerServices;
using Unity.Burst.Intrinsics;
using Unity.Mathematics;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Validation.Core.Validators
{
	/// <summary>
	/// Leaf scanning shared by <see cref="StructuralValidator{TUnits}"/> and <see cref="SchemaValidator{TUnits}"/>.
	/// </summary>
	/// <remarks>
	/// Every method takes the cursor by value and returns the cursor after the token, or -1 after writing the error to
	/// <c>result</c>. The cursor therefore stays in a register inside the loops instead of being stored through
	/// <c>this</c> on every code unit (the validators' result pointer may alias their fields, so Burst can't keep a
	/// field in a register).
	/// </remarks>
	internal static unsafe class JsonScanner<TUnits> where TUnits : struct, ICodeUnits
	{
		// Bits 9 ('\t'), 10 ('\n'), 13 ('\r') and 32 (' ')
		private const ulong WhitespaceBits = (1ul << 9) | (1ul << 10) | (1ul << 13) | (1ul << 32);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool IsWhitespace(int c) => (uint)c <= 32u && ((WhitespaceBits >> c) & 1ul) != 0;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool IsDigit(int c) => (uint)(c - '0') <= 9u;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool IsLetter(int c) => (uint)((c | 0x20) - 'a') <= 25u;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool IsHexDigit(int c) => IsDigit(c) || (uint)((c | 0x20) - 'a') <= 5u;

		/// <summary>Index of the first non-whitespace unit at or after <paramref name="index"/>, or the length.</summary>
		/// <remarks>A plain loop on purpose: only inputs under 128 units come here, where a run is a line break and a few
		/// spaces. 8 units at a time (<see cref="JsonTextSearch{TUnits}.SkipWhitespaces"/>) made them 20-34% slower.</remarks>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int SkipWhitespaces(byte* data, int length, int index)
		{
			var units = default(TUnits);

			while (index < length && IsWhitespace(units.Load(data, index)))
				index++;

			return index;
		}

		/// <summary>
		/// Skips a string whose opening quote is at <paramref name="index"/>, validating it as RFC 8259 requires: escapes
		/// (surrogate escapes paired), no raw control characters, well-formed UTF-8 or paired UTF-16 surrogates. Returns
		/// the index after the closing quote, or -1.
		/// </summary>
		/// <remarks>Not inlined: its SWAR constants would make every caller (the per-value dispatch) save and
		/// restore four more registers on every value, strings or not (measured: -31% on an integer array).</remarks>
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static int SkipString(byte* data, int length, int index, JsonOperationResult* result)
		{
			var units = default(TUnits);
			var lanes = units.UnitsPerChunk;

			// Skip the opening quote
			index++;

			while (true)
			{
				// Whole chunks, unaligned: x64 handles unaligned 8-byte loads at full speed
				while (index <= length - lanes)
				{
					var mask = units.StringStopMask(data, index);

					if (mask != 0)
					{
						index += units.LowestLane(mask);
						goto Found;
					}

					index += lanes;
				}

				// Tail shorter than a chunk
				while (index < length)
				{
					if (units.IsStringStop(units.Load(data, index)))
						goto Found;

					index++;
				}

				JsonOperationResult.UnexpectedEndWhileParsingString(index, out *result);
				return -1;

				Found:
				var c = units.Load(data, index);

				if (c == '"')
					return index + 1;

				// An escape, a control character or a multi-unit character: validate it and continue after it
				if (c == '\\')
					index = HandleEscape(data, length, index, result);
				else if (c < 0x20)
				{
					JsonOperationResult.UnescapedControlCharacter(index, c, out *result);
					return -1;
				}
				else
					index = units.SkipMultiUnit(data, length, index, result);

				if (index < 0)
					return -1;
			}
		}

		/// <summary>
		/// Validates the escape sequence whose backslash is at <paramref name="index"/>. Returns the index after it,
		/// or -1. A high surrogate escape (<c>\uD800</c>-<c>\uDBFF</c>) must be followed by a low one
		/// (<c>\uDC00</c>-<c>\uDFFF</c>), and a low one must follow a high one.
		/// </summary>
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static int HandleEscape(byte* data, int length, int index, JsonOperationResult* result)
		{
			var units = default(TUnits);
			var backslash = index;

			// Skip '\'
			index++;

			if ((uint)index >= (uint)length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingString(index, out *result);
				return -1;
			}

			var c = units.Load(data, index);

			if (c == '"' || c == '\\' || c == '/' || c == 'b' || c == 'f' || c == 'n' || c == 'r' || c == 't')
				return index + 1;

			if (c != 'u')
			{
				JsonOperationResult.InvalidEscapeCharacter(index, (char)c, out *result);
				return -1;
			}

			index++;

			var code = ReadHex4(data, length, index, result);

			if (code < 0)
				return -1;

			index += 4;

			if ((uint)(code - 0xD800) >= 0x800u)
				return index;

			// A surrogate: a high one must be followed by "\u" and a low one. ReadHex4 left a unit after the digits
			if (code < 0xDC00 && units.Load(data, index) == '\\')
			{
				if (index + 1 >= length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingString(index + 1, out *result);
					return -1;
				}

				if (units.Load(data, index + 1) == 'u')
				{
					var low = ReadHex4(data, length, index + 2, result);

					if (low < 0)
						return -1;

					if ((uint)(low - 0xDC00) < 0x400u)
						return index + 6;
				}
			}

			JsonOperationResult.LoneSurrogateEscape(backslash, code, out *result);
			return -1;
		}

		/// <summary>
		/// The four hex digits at <paramref name="index"/> of a <c>\u</c> escape as a number, or -1 after writing the
		/// error. As in the twins, a unit must follow the digits (at least the closing quote).
		/// </summary>
		private static int ReadHex4(byte* data, int length, int index, JsonOperationResult* result)
		{
			var units = default(TUnits);

			if (index + 4 >= length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingString(index, out *result);
				return -1;
			}

			var code = 0;

			for (var i = 0; i < 4; i++)
			{
				var c = units.Load(data, index + i);

				if (IsHexDigit(c) == false)
				{
					JsonOperationResult.InvalidUnicodeEscapeCharacter(index + i, (char)c, out *result);
					return -1;
				}

				code = (code << 4) | (c <= '9' ? c - '0' : (c | 0x20) - 'a' + 10);
			}

			return code;
		}

		/// <summary>
		/// Skips <c>true</c>, <c>false</c> or <c>null</c> at <paramref name="index"/>. Returns the index after it, or -1.
		/// </summary>
		/// <remarks>Only the literal itself: what follows it is the caller's to check.</remarks>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int SkipLiteral(byte* data, int length, int index, JsonOperationResult* result)
		{
			var units = default(TUnits);
			var remaining = length - index;

			if (remaining >= 4 && (units.IsTrue(data, index) || units.IsNull(data, index)))
				return index + 4;

			if (remaining >= 5 && units.IsFals(data, index) && units.Load(data, index + 4) == 'e')
				return index + 5;

			JsonOperationResult.InvalidLiteral(index, out *result);
			return -1;
		}

		/// <summary>
		/// Skips a number (optional minus, integer, fraction, exponent) starting at <paramref name="index"/>. Returns
		/// the index after it, or -1.
		/// </summary>
		public static int SkipNumber(byte* data, int length, int index, JsonOperationResult* result)
		{
			if (X86.Sse2.IsSse2Supported && length - index >= DigitClassifier.WindowUnits)
				return SkipNumberWindow(data, length, index, result);

			return SkipNumberScalar(data, length, index, result);
		}

		/// <summary>
		/// Numbers are scanned by where they end, so stage 2 should fetch the next structural first: ARM. x86 has no use for
		/// it, and fetching first cost it up to 9% on numbers.
		/// </summary>
		/// <remarks>
		/// A property, because stage 2 must not test IsNeonSupported itself: with a goto out of such an if, Burst 1.8.29
		/// drops the rest of the method and leaves an abort in its place, without an error.
		/// </remarks>
		public static bool UsesNextStructural
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => Arm.Neon.IsNeonSupported;
		}

		/// <summary><see cref="ICodeUnits.DigitMask"/> is a vector instruction here, not a loop.</summary>
		/// <remarks>A property for the reason above: a direct test around a block that returns left an abort on ARM.</remarks>
		public static bool HasDigitMask
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => X86.Sse2.IsSse2Supported || Arm.Neon.IsNeonSupported;
		}

		/// <summary>
		/// <see cref="SkipNumber(byte*, int, int, JsonOperationResult*)"/> for a caller that knows the next structural
		/// after the number, <paramref name="next"/>.
		/// </summary>
		/// <remarks>
		/// Only ARM uses it. Getting a mask out of a vector register is slow there, too slow for the few digits most numbers
		/// have, so numbers that fit 8 bytes are checked in a general register, and only longer ones by vectors.
		/// </remarks>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int SkipNumber(byte* data, int length, int index, int next, JsonOperationResult* result)
		{
			if (Arm.Neon.IsNeonSupported && length - index >= DigitClassifier.WindowUnits)
			{
				if (next - index <= default(TUnits).UnitsPerChunk && IsWholeNumber(data, index, next))
					return next;

				return SkipLongNumber(data, length, index, result);
			}

			return SkipNumber(data, length, index, result);
		}

		/// <summary>
		/// The 1 to 8 bytes of units in [index, next) are a number without fraction and exponent. All 8 bytes at
		/// <paramref name="index"/> must be readable.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static bool IsWholeNumber(byte* data, int index, int next)
		{
			var units = default(TUnits);
			var lanes = units.UnitsPerChunk;
			var laneBits = 64 / lanes;
			var unitMask = (1ul << laneBits) - 1;

			var chunk = units.LoadChunk(data, index);
			var sign = (chunk & unitMask) == '-' ? 1 : 0;
			var digits = next - index - sign;
			chunk >>= sign * laneBits;

			// 'lanes' if every unit is a digit
			var run = units.LowestLane(units.NonDigitLanes(chunk));

			return (digits > 0) & (run >= digits) & ((digits == 1) | ((chunk & unitMask) != '0'));
		}

		// A function of its own: inlined, it would cost the callers' registers
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static int SkipLongNumber(byte* data, int length, int index, JsonOperationResult* result) =>
			SkipNumberWindow(data, length, index, result);

		/// <summary>
		/// <see cref="SkipNumber"/> over a digit mask of the <see cref="DigitClassifier.WindowUnits"/> units at
		/// <paramref name="index"/> (all readable): each run of digits is skipped with one tzcnt, not a unit at a time,
		/// so the end of a number costs no mispredicted loop exit. A number reaching the end of the window goes
		/// through <see cref="SkipNumberScalar"/> from its start. Errors and positions are the scalar scan's.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static int SkipNumberWindow(byte* data, int length, int index, JsonOperationResult* result)
		{
			const int window = DigitClassifier.WindowUnits;

			var units = default(TUnits);

			// Bits 32-63 set: a run stops at the end of the window
			var nonDigits = ~(ulong)units.DigitMask(data, index);
			var offset = units.Load(data, index) == '-' ? 1 : 0;

			// Integer part: '0' alone, or 1-9 and more digits
			var run = math.tzcnt(nonDigits >> offset);

			if (run == 0)
			{
				JsonOperationResult.InvalidIntegerPart(index + offset, out *result);
				return -1;
			}

			if (units.Load(data, index + offset) == '0' && run > 1)
			{
				JsonOperationResult.LeadingZero(index + offset + 1, out *result);
				return -1;
			}

			offset += run;

			if (Hint.Unlikely(offset >= window))
				return SkipNumberScalar(data, length, index, result);

			var c = units.Load(data, index + offset);

			// Optional fraction part
			if (c == '.')
			{
				offset++;
				run = math.tzcnt(nonDigits >> offset);

				if (Hint.Unlikely(offset + run >= window))
					return SkipNumberScalar(data, length, index, result);

				if (run == 0)
				{
					JsonOperationResult.MissingFractionDigits(index + offset, out *result);
					return -1;
				}

				offset += run;
				c = units.Load(data, index + offset);
			}

			// Optional exponent part
			if ((c | 0x20) == 'e')
			{
				offset++;

				if (Hint.Unlikely(offset >= window))
					return SkipNumberScalar(data, length, index, result);

				c = units.Load(data, index + offset);

				if (c == '+' || c == '-')
					offset++;

				run = math.tzcnt(nonDigits >> offset);

				if (Hint.Unlikely(offset + run >= window))
					return SkipNumberScalar(data, length, index, result);

				if (run == 0)
				{
					JsonOperationResult.MissingExponentDigits(index + offset, out *result);
					return -1;
				}

				offset += run;
			}

			return index + offset;
		}

		/// <summary>
		/// The parts of a valid decimal number whose first digit is at <paramref name="index"/>, by the same digit mask as
		/// <see cref="SkipNumberWindow"/>. Returns the index after the number, or -1 for the caller to take a unit at a time:
		/// an invalid number, or one that reaches the end of the window.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static int ScanDecimalWindow(byte* data, int index, out JsonDecimalParts parts)
		{
			const int window = DigitClassifier.WindowUnits;

			var units = default(TUnits);
			var nonDigits = ~(ulong)units.DigitMask(data, index);
			parts = default;

			var offset = math.tzcnt(nonDigits);
			parts.Whole = new RangeInt(index, offset);

			// No digit, a leading zero, or no unit left to look at
			if (Hint.Unlikely((offset == 0) | (offset >= window) | ((offset > 1) & (units.Load(data, index) == '0'))))
				return -1;

			var c = units.Load(data, index + offset);

			if (c == '.')
			{
				offset++;
				var run = math.tzcnt(nonDigits >> offset);

				if (Hint.Unlikely((run == 0) | (offset + run >= window)))
					return -1;

				parts.Fraction = new RangeInt(index + offset, run);
				offset += run;
				c = units.Load(data, index + offset);
			}

			if ((c | 0x20) == 'e')
			{
				offset++;

				if (Hint.Unlikely(offset >= window))
					return -1;

				c = units.Load(data, index + offset);

				if (c == '+' || c == '-')
					offset++;

				var run = math.tzcnt(nonDigits >> offset);

				if (Hint.Unlikely((run == 0) | (offset + run >= window)))
					return -1;

				parts.Exponent = new RangeInt(index + offset, run);
				offset += run;
			}

			return index + offset;
		}

		/// <summary><see cref="SkipNumber"/> a unit at a time: near the end of the input, and off x86.</summary>
		internal static int SkipNumberScalar(byte* data, int length, int index, JsonOperationResult* result)
		{
			var units = default(TUnits);

			if (units.Load(data, index) == '-')
				index++;

			if ((uint)index >= (uint)length)
			{
				JsonOperationResult.UnexpectedEndAfterMinus(index, out *result);
				return -1;
			}

			// Integer part
			var c = units.Load(data, index);

			if (c == '0')
			{
				index++;

				if (index < length && IsDigit(units.Load(data, index)))
				{
					JsonOperationResult.LeadingZero(index, out *result);
					return -1;
				}
			}
			else if ((uint)(c - '1') <= 8u)
			{
				index++;

				while (index < length && IsDigit(units.Load(data, index)))
					index++;
			}
			else
			{
				JsonOperationResult.InvalidIntegerPart(index, out *result);
				return -1;
			}

			// Optional fraction part
			if (index < length && units.Load(data, index) == '.')
			{
				index++;

				if ((uint)index >= (uint)length || IsDigit(units.Load(data, index)) == false)
				{
					JsonOperationResult.MissingFractionDigits(index, out *result);
					return -1;
				}

				while (index < length && IsDigit(units.Load(data, index)))
					index++;
			}

			// Optional exponent part
			if (index < length && (units.Load(data, index) | 0x20) == 'e')
			{
				index++;

				if (index < length && units.Load(data, index) is '+' or '-')
					index++;

				if ((uint)index >= (uint)length || IsDigit(units.Load(data, index)) == false)
				{
					JsonOperationResult.MissingExponentDigits(index, out *result);
					return -1;
				}

				index++;

				while (index < length && IsDigit(units.Load(data, index)))
					index++;
			}

			return index;
		}
	}
}
