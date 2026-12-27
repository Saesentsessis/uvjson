using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Compiler;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Saesentsessis.Json.Schema.Validation.Core.Duplicates;
using Unity.Burst.CompilerServices;
using Unity.Mathematics;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Validation.Core.Validators
{
	/// <summary>
	/// The leaf checks of schema validation, shared by <see cref="SchemaValidator{TUnits}"/> and
	/// <see cref="TwoStageSchemaValidator{TUnits,TSource}"/> so their error reports can't drift: type mismatches,
	/// numbers against their node, literals, keys and the seen-set.
	/// </summary>
	/// <remarks>
	/// Like <see cref="JsonScanner{TUnits}"/>, every scan takes the cursor by value and returns the cursor after the
	/// token, or -1 after writing the error to <c>result</c>.
	/// </remarks>
	internal static unsafe class JsonSchemaLeaves<TUnits> where TUnits : struct, ICodeUnits
	{
		/// <summary><see cref="FindByTable"/>: the table can't tell.</summary>
		public const int UnknownKey = -1;

		/// <summary><see cref="FindByTable"/>: a valid key that is no property of the object.</summary>
		public const int UndeclaredKey = -2;

		/// <summary>Reports a value of the wrong type for a node of type <paramref name="nodeType"/>.</summary>
		/// <remarks>A <see cref="JsonSchemaType.Reference"/> node writes nothing, as before step 4f.</remarks>
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static void ValueMissMatch(int index, JsonSchemaType nodeType, JsonOperationResult* result)
		{
			switch (nodeType)
			{
				case JsonSchemaType.Object:
					JsonOperationResult.ValueIsNotAnObject(index, out *result);
					break;
				case JsonSchemaType.Array:
					JsonOperationResult.ValueIsNotAnArray(index, out *result);
					break;
				case JsonSchemaType.String:
					JsonOperationResult.ValueIsNotAString(index, out *result);
					break;
				case JsonSchemaType.Number:
					JsonOperationResult.ValueIsNotANumber(index, out *result);
					break;
				case JsonSchemaType.Boolean:
					JsonOperationResult.ValueIsNotABoolean(index, out *result);
					break;
			}
		}

		#region Numbers

		/// <summary>
		/// A number at <paramref name="index"/> (its '-' or first digit) against a number node: whole or decimal, and
		/// within the node's bounds.
		/// </summary>
		/// <param name="next">Where the next token starts, or the length if that isn't known: only a hint at how long the
		/// number is.</param>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int ParseNumber(byte* data, int length, int index, int next, RuntimeJsonSchemaNode* node,
			JsonOperationResult* result)
		{
			var negative = default(TUnits).Load(data, index) == '-';

			if (negative)
			{
				// Skip '-'
				index++;

				if (index >= length)
				{
					JsonOperationResult.UnexpectedEndAfterMinus(index, out *result);
					return -1;
				}
			}

			// Only a number that isn't a long is tested again
			if (node->IsLong == false)
			{
				return Hint.Unlikely(node->IsUnsigned)
					? ParseUnsigned(data, length, index, next, node, negative, result)
					: ParseDecimal(data, length, index, next, node, negative, result);
			}

			if (node->HasAnyBound)
				return ParseLong(data, length, index, next, node, negative, result);

			// GetNumberLength expects a digit at the pointer
			if (negative && JsonScanner<TUnits>.IsDigit(default(TUnits).Load(data, index)) == false)
			{
				JsonOperationResult.InvalidIntegerPart(index, out *result);
				return -1;
			}

			var digits = default(TUnits).GetNumberLength(data, index, length - index, negative);

			return Hint.Likely(digits != 0) ? index + digits : RejectWholeNumber(data, index, result);
		}

		// What GetNumberLength turns down: a zero with more digits after it, or a number that no long can hold
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static int RejectWholeNumber(byte* data, int index, JsonOperationResult* result)
		{
			if (default(TUnits).Load(data, index) == '0')
				JsonOperationResult.LeadingZero(index + 1, out *result);
			else
				JsonOperationResult.WholeNumberOverflow(index, out *result);

			return -1;
		}

		/// <summary>A whole number against a node with limits that a <c>long</c> can hold.</summary>
		/// <remarks>The next one has the same parameters, so that it is reached by a jump, without a stack frame here.</remarks>
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static int ParseLong(byte* data, int length, int index, int next, RuntimeJsonSchemaNode* node, bool negative,
			JsonOperationResult* result)
		{
			if (Hint.Likely(length - index >= JsonUnsignedNumbers<TUnits>.WindowUnits))
			{
				var isValid = JsonUnsignedNumbers<TUnits>.TryReadWindow(data, index, out var digits, out var magnitude);

				// Less one if there is a minus: then all bits but the first are free for both signs (-0 goes on to CheckLong), and
				// flipping them gives the negative value
				var sign = negative ? 1ul : 0ul;
				magnitude -= sign;
				var value = magnitude ^ (0ul - sign);

				// Both limits at once: below the minimum it wraps to more than the range has. No digits: only after a minus
				if (Hint.Likely(isValid & (digits != 0) & ((long)magnitude >= 0) &
				                (value - (ulong)node->MinLong <= (ulong)node->MaxLong - (ulong)node->MinLong)))
					return index + digits;
			}

			return CheckLong(data, length, index, next, node, negative, result);
		}

		// The same for every number: near the end of the input, and those that fail
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static int CheckLong(byte* data, int length, int index, int next, RuntimeJsonSchemaNode* node, bool negative,
			JsonOperationResult* result)
		{
			var units = default(TUnits);

			if (negative && JsonScanner<TUnits>.IsDigit(units.Load(data, index)) == false)
			{
				JsonOperationResult.InvalidIntegerPart(index, out *result);
				return -1;
			}

			var digits = units.GetNumberLength(data, index, length - index, negative);

			if (digits == 0)
				return RejectWholeNumber(data, index, result);

			var magnitude = units.ParseDigits(data, index, digits);
			var value = negative ? -magnitude : magnitude;
			var end = index + digits;

			if (value < node->MinLong)
			{
				JsonOperationResult.WholeNumberIsTooSmall(end, node->MinLong, out *result);
				return -1;
			}

			if (value > node->MaxLong)
			{
				JsonOperationResult.WholeNumberIsTooLarge(end, node->MaxLong, out *result);
				return -1;
			}

			return end;
		}

		/// <summary>A whole number against a node with limits that a <c>long</c> can't hold.</summary>
		/// <remarks>The next one has the same parameters, so that it is reached by a jump, without a stack frame here.</remarks>
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static int ParseUnsigned(byte* data, int length, int index, int next, RuntimeJsonSchemaNode* node,
			bool negative, JsonOperationResult* result)
		{
			if (Hint.Likely((negative == false) & (length - index >= JsonUnsignedNumbers<TUnits>.WindowUnits)))
			{
				var isValid = JsonUnsignedNumbers<TUnits>.TryReadWindow(data, index, out var digits, out var value);

				// Both limits at once: below the minimum it wraps to more than the range has
				if (Hint.Likely(isValid & (value - node->MinULong <= node->MaxULong - node->MinULong)))
					return index + digits;
			}

			return CheckUnsigned(data, length, index, next, node, negative, result);
		}

		// The same for every number: near the end of the input, and those that fail
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static int CheckUnsigned(byte* data, int length, int index, int next, RuntimeJsonSchemaNode* node,
			bool negative, JsonOperationResult* result)
		{
			if (negative && JsonScanner<TUnits>.IsDigit(default(TUnits).Load(data, index)) == false)
			{
				JsonOperationResult.InvalidIntegerPart(index, out *result);
				return -1;
			}

			if (JsonUnsignedNumbers<TUnits>.TryRead(data, length, index, out var digits, out var value) == false)
				return RejectWholeNumber(data, index, result);

			// -0 is 0
			if (value < node->MinULong || (negative && value != 0))
			{
				JsonOperationResult.UnsignedNumberIsTooSmall(index + digits, node->MinULong, out *result);
				return -1;
			}

			if (value > node->MaxULong)
			{
				JsonOperationResult.UnsignedNumberIsTooLarge(index + digits, node->MaxULong, out *result);
				return -1;
			}

			return index + digits;
		}

		/// <summary>A decimal number at <paramref name="index"/>, sign already consumed.</summary>
		/// <remarks>Not inlined: the callers keep their registers for the walk.</remarks>
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static int ParseDecimal(byte* data, int length, int index, int next, RuntimeJsonSchemaNode* node,
			bool negative, JsonOperationResult* result)
		{
			// ARM: getting a mask out of a vector register costs more than a short number takes in a general one
			if (JsonScanner<TUnits>.UsesNextStructural && next - index <= 8 && length - index >= 8 &&
			    TryScanShortDecimal(data, index, out var wholeDigits, out var fractionDigits, out var shortEnd))
			{
				if (node->HasAnyBound == false)
					return shortEnd;

				var value = ParseShortDecimal(data, index, wholeDigits, fractionDigits);

				return ValidateDecimalRange(shortEnd, node, negative ? -value : value, result) ? shortEnd : -1;
			}

			if (JsonScanner<TUnits>.HasDigitMask && length - index >= DigitClassifier.WindowUnits)
			{
				var end = JsonScanner<TUnits>.ScanDecimalWindow(data, index, out var parts);

				if (Hint.Likely(end >= 0))
				{
					// Up to 7 digits and a point
					if (node->HasAnyBound && end - index <= 8 && parts.Exponent.length == 0)
					{
						var value = ParseShortDecimal(data, index, parts.Whole.length, parts.Fraction.length);

						return ValidateDecimalRange(end, node, negative ? -value : value, result) ? end : -1;
					}

					return ValidateDecimal(data, end, parts, node, negative, result);
				}
			}

			return ParseDecimalScalar(data, length, index, node, negative, result);
		}

		/// <summary>
		/// The parts of a valid decimal of at most 7 units without an exponent, from the 8 units at <paramref name="index"/>.
		/// False for all others.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool TryScanShortDecimal(byte* data, int index, out int wholeDigits, out int fractionDigits, out int end)
		{
			var bytes = default(TUnits).LoadNarrow(data, index);

			// 0x80 in every byte that isn't a digit
			var digits = bytes ^ 0x3030_3030_3030_3030ul;
			var others = (((digits & 0x7F7F_7F7F_7F7F_7F7Ful) + 0x7676_7676_7676_7676ul) | digits) & 0x8080_8080_8080_8080ul;

			// Units before the first that isn't a digit, and before the second (8 if there is none)
			var first = math.tzcnt(others) >> 3;
			var second = math.tzcnt(others & (others - 1)) >> 3;
			var hasPoint = first < 8 && ((bytes >> (first * 8)) & 0xFF) == '.';
			var total = math.select(first, second, hasPoint);

			wholeDigits = first;
			fractionDigits = math.select(0, second - first - 1, hasPoint);
			end = index + total;

			// The number and the unit after it are here, digits before and after the point, no leading zero
			return (total < 8) & (first > 0) & (hasPoint == false | fractionDigits > 0) &
			       (first == 1 | (digits & 0xFF) != 0) && ((bytes >> (total * 8)) & 0xDF) != 'E';
		}

		/// <summary>
		/// The value of a decimal without an exponent and of up to 8 units, point included, from the 8 units at
		/// <paramref name="index"/>: no branch on how many digits there are.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static double ParseShortDecimal(byte* data, int index, int wholeDigits, int fractionDigits)
		{
			var digits = default(TUnits).LoadNarrow(data, index) & 0x0F0F_0F0F_0F0F_0F0Ful;

			// Close the gap of the point, then move the last digit to the top byte
			var wholeMask = ulong.MaxValue >> (64 - 8 * wholeDigits);
			var packed = (digits & wholeMask) | ((digits >> 8) & ~wholeMask);

			return NumberParsingUtils.DivideByPowerOfTen(
				Int64Parser.Parse8Digits(packed << (64 - 8 * (wholeDigits + fractionDigits))), fractionDigits);
		}

		/// <summary><see cref="ParseDecimal"/> a unit at a time: near the end of the input, for long or invalid numbers, and
		/// without SSE2 or NEON.</summary>
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static int ParseDecimalScalar(byte* data, int length, int index, RuntimeJsonSchemaNode* node, bool negative,
			JsonOperationResult* result)
		{
			JsonDecimalParts parts;

			if (default(TUnits).ParseDecimalNumber(data, length, ref index, ref *result, out parts.Whole, out parts.Fraction,
				    out parts.Exponent) == false)
				return -1;

			return ValidateDecimal(data, index, parts, node, negative, result);
		}

		// The end of the number, or -1. The value only matters against bounds, or if it might be too large for a double
		// (up to 200 digits and an exponent of two stay below 1E+300)
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int ValidateDecimal(byte* data, int end, in JsonDecimalParts parts, RuntimeJsonSchemaNode* node,
			bool negative, JsonOperationResult* result)
		{
			return node->HasAnyBound | (parts.Exponent.length > 2) | (parts.Whole.length > 200)
				? ValidateDecimalValue(data, end, parts, node, negative, result)
				: end;
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static int ValidateDecimalValue(byte* data, int end, in JsonDecimalParts parts, RuntimeJsonSchemaNode* node,
			bool negative, JsonOperationResult* result)
		{
			var value = default(TUnits).ParseFloat64(data, parts.Whole, parts.Fraction, parts.Exponent);

			if (Hint.Unlikely(value > double.MaxValue))
			{
				JsonOperationResult.DecimalNumberOverflow(end, out *result);
				return -1;
			}

			return ValidateDecimalRange(end, node, negative ? -value : value, result) ? end : -1;
		}

		private static bool ValidateDecimalRange(int end, RuntimeJsonSchemaNode* node, double value,
			JsonOperationResult* result)
		{
			// Relative tolerance for decimal comparisons (14 decimal places of safety), scaled by the magnitude of the numbers
			// being compared. Only a value past the bound needs it
			const double RelativeTolerance = 1e-14;

			if (node->HasMinBound && Hint.Unlikely(value < node->MinDouble))
			{
				var margin = math.max(math.abs(value), math.abs(node->MinDouble)) * RelativeTolerance;

				if (value < node->MinDouble - margin)
				{
					JsonOperationResult.DecimalNumberIsTooSmall(end, node->MinDouble, out *result);
					return false;
				}
			}

			if (node->HasMaxBound && Hint.Unlikely(value > node->MaxDouble))
			{
				var margin = math.max(math.abs(value), math.abs(node->MaxDouble)) * RelativeTolerance;

				if (value > node->MaxDouble + margin)
				{
					JsonOperationResult.DecimalNumberIsTooLarge(end, node->MaxDouble, out *result);
					return false;
				}
			}

			return true;
		}

		#endregion

		#region Literals

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int SkipNull(byte* data, int length, int index, JsonOperationResult* result)
		{
			if (length - index >= 4 && default(TUnits).IsNull(data, index))
				return index + 4;

			JsonOperationResult.InvalidNullLiteral(index, out *result);
			return -1;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int SkipBoolean(byte* data, int length, int index, JsonOperationResult* result)
		{
			var units = default(TUnits);
			var remaining = length - index;

			if (remaining >= 4 && units.IsTrue(data, index))
				return index + 4;

			if (remaining >= 5 && units.IsFals(data, index) && units.Load(data, index + 4) == 'e')
				return index + 5;

			JsonOperationResult.InvalidBooleanLiteral(index, out *result);
			return -1;
		}

		#endregion

		#region Keys and the seen-set

		/// <summary>
		/// Skips the key whose opening quote is at <paramref name="index"/>: any valid JSON string. Returns the index after
		/// its closing quote, or -1.
		/// </summary>
		public static int SkipKey(byte* data, int length, int index, JsonOperationResult* result)
		{
			var end = JsonScanner<TUnits>.SkipString(data, length, index, result);

			if (end < 0 && result->ErrorCode == JsonOperationError.UnexpectedEndWhileParsingString)
				JsonOperationResult.UnexpectedEndInsideKey(result->CharacterIndex, index, out *result);

			return end;
		}

		/// <summary>
		/// Reads the key whose opening quote is at <paramref name="index"/> and searches an object's properties for it:
		/// <paramref name="match"/> is its index among them, or -1. Returns the index after the closing quote, or -1 after
		/// writing the error.
		/// </summary>
		public static int SearchKey(byte* data, int length, int index, RuntimeJsonSchemaProperty* properties, int count,
			byte* keys, JsonOperationResult* result, out int match)
		{
			var units = default(TUnits);
			var start = index + 1;
			var end = start;
			var hash = StringUtils.FNV64Offset;
			var c = 0;

			match = -1;

			// A plain key (SchemaKeyTable.IsPlain) is hashed on the way to its end
			for (; end < length; end++)
			{
				c = units.Load(data, end);

				// One branch for all three
				if (((uint)(c - 0x20) >= 0x60u) | (c == '"') | (c == '\\'))
					break;

				hash = (hash ^ (ulong)c) * StringUtils.FNV64Prime;
			}

			if (Hint.Unlikely(end >= length))
			{
				JsonOperationResult.UnexpectedEndInsideKey(end, index, out *result);
				return -1;
			}

			if (Hint.Unlikely(c != '"' || end == start))
				return SearchDecodedKey(data, length, index, properties, count, keys, result, out match);

			match = FindProperty(properties, count, keys, (int)hash, data, length, start, end - start);
			return end + 1;
		}

		/// <summary><see cref="SearchKey"/> for a key with escapes or non-ASCII characters, or an empty one.</summary>
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static int SearchDecodedKey(byte* data, int length, int index, RuntimeJsonSchemaProperty* properties,
			int count, byte* keys, JsonOperationResult* result, out int match)
		{
			match = -1;

			var end = SkipKey(data, length, index, result);

			if (end < 0)
				return -1;

			var hash = JsonKeyReader<TUnits>.Hash(data, index + 1, end - 1);

			// Escapes can also spell a plain key
			for (var i = 0; i < count; i++)
			{
				if (properties[i].KeyHash != hash || JsonKeyReader<TUnits>.Equals(data, index + 1, end - 1,
					    keys + properties[i].KeyOffset, properties[i].KeyLength) == false)
					continue;

				match = i;
				break;
			}

			return end;
		}

		/// <summary>
		/// The key whose first unit is at <paramref name="index"/> is exactly the text of
		/// <paramref name="property"/>, closing quote included. A match needs no other check: only plain keys can
		/// (<see cref="RuntimeJsonSchemaProperty.PlainKeyLength"/>), and those are valid.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool IsKeyAt(byte* data, int length, int index, RuntimeJsonSchemaProperty* property, byte* keys)
		{
			var keyLength = property->PlainKeyLength;

			// Both the key and its quote are inside the input, and the key is a plain one
			if ((uint)(keyLength - 1) >= (long)length - index - 1)
				return false;

			return default(TUnits).Load(data, index + keyLength) == '"' &&
			       default(TUnits).KeyEquals(data, index, length - index, keys + property->KeyOffset, keyLength);
		}

		/// <summary>
		/// Index of the property whose key starts at <paramref name="index"/>, by the object's table
		/// (<see cref="SchemaKeyTables"/>), <see cref="UndeclaredKey"/>, or <see cref="UnknownKey"/>: read the key with
		/// <see cref="SearchKey"/>. That is for keys over 15 units, the last units of the input, objects without a table, and
		/// keys that aren't plain.
		/// </summary>
		/// <remarks>No loop and no branch on the key's length or on which one it is: out of order, both are unpredictable, and a
		/// mispredicted branch costs more than the lookup.</remarks>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int FindByTable(RuntimeJsonSchemaProperty* properties, int count, byte* keys, byte* table, byte* data,
			int length, int index)
		{
			if (count > SchemaKeyTables.MaxProperties || length - index < 16)
				return UnknownKey;

			var seed = SchemaKeyTables.Seed(table, count);

			if (seed == 0)
				return UnknownKey;

			var units = default(TUnits);
			var keyLength = units.UnitsBeforeQuote(data, index);

			if (Hint.Unlikely((uint)(keyLength - 1) >= SchemaKeyTables.MaxKeyLength))
				return UnknownKey;

			var lowMask = SchemaKeyTables.LowMask(keyLength);
			var highMask = SchemaKeyTables.HighMask(keyLength);
			var low = units.LoadNarrow(data, index) & lowMask;
			var high = units.LoadNarrow(data, index + 8) & highMask;

			var property = (int)table[SchemaKeyTables.Slot(low, high, seed, count)];

			// Readable to the end: the key block is padded
			var key = keys + properties[property].KeyOffset;
			var differ = ((MemoryUtils.Load64(key) & lowMask) ^ low) | ((MemoryUtils.Load64(key + 8) & highMask) ^ high) |
			             (uint)(properties[property].PlainKeyLength ^ keyLength);

			if (differ == 0)
				return property;

			// A plain key is valid, and the table has every plain key this short
			return ((NarrowText.NotPlainBytes(low) & lowMask) | (NarrowText.NotPlainBytes(high) & highMask)) == 0
				? UndeclaredKey
				: UnknownKey;
		}

		/// <summary>
		/// Index of the schema property whose key is the <paramref name="keyLength"/> plain units at
		/// <paramref name="index"/>, or -1. The hash only filters: another key can share it.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int FindProperty(RuntimeJsonSchemaProperty* properties, int count, byte* keys, int hash,
			byte* data, int length, int index, int keyLength)
		{
			for (var i = 0; i < count; i++)
			{
				if (properties[i].KeyHash == hash && properties[i].PlainKeyLength == keyLength &&
				    default(TUnits).KeyEquals(data, index, length - index, keys + properties[i].KeyOffset, keyLength))
					return i;
			}

			return -1;
		}

		/// <summary>The first <paramref name="requiredCount"/> bits of <paramref name="seen"/> are all set.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool AllRequiredSeen(ulong* seen, int requiredCount)
		{
			var fullWords = requiredCount >> 6;

			for (var i = 0; i < fullWords; i++)
			{
				if (seen[i] != ulong.MaxValue)
					return false;
			}

			var rest = requiredCount & 63;
			var mask = (1ul << rest) - 1;

			return rest == 0 || (seen[fullWords] & mask) == mask;
		}

		/// <summary>
		/// Reports the first required property of <paramref name="node"/> that isn't in <paramref name="seen"/>, and how many
		/// there are. A null set is an empty object's.
		/// </summary>
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static void MissingRequired(int position, in RuntimeJsonSchemaNode node, ulong* seen, JsonOperationResult* result)
		{
			var first = 0;
			var count = 0;

			for (var i = node.RequiredPropertiesCount - 1; i >= 0; i--)
			{
				if (seen != null && (seen[i >> 6] >> (i & 63) & 1) != 0)
					continue;

				first = i;
				count++;
			}

			JsonOperationResult.MissingRequiredFields(position, node.PropertiesStartIndex + first, count, out *result);
		}

		#endregion
	}
}
