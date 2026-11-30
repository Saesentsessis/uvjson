using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Runtime;
using Saesentsessis.Json.Schema.Utils;
using Unity.Mathematics;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Validation.Core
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
		/// <summary>Reports a value of the wrong type for a node of type <paramref name="nodeType"/>.</summary>
		/// <remarks>A <see cref="JsonSchemaType.Reference"/> node writes nothing, as before step 4f.</remarks>
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static void ValueMissMatch(int index, JsonSchemaType nodeType, JsonOperationResult* result)
		{
			switch (nodeType)
			{
				case JsonSchemaType.Null:
					JsonOperationResult.ValueIsNotANull(index, out *result);
					break;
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
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int ParseNumber(byte* data, int length, int index, RuntimeJsonSchemaNode* node,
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

			if (node->IsWholeNumber == false)
				return ParseDecimal(data, length, index, node, negative, result);

			// GetNumberLength expects a digit at the pointer
			if (negative && JsonScanner<TUnits>.IsDigit(default(TUnits).Load(data, index)) == false)
			{
				JsonOperationResult.InvalidIntegerPart(index, out *result);
				return -1;
			}

			return ParseWholeDigits(data, length, index, node, negative, result);
		}

		/// <summary>Whole-number digits at <paramref name="index"/> (a digit is there), sign already consumed.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int ParseWholeDigits(byte* data, int length, int index, RuntimeJsonSchemaNode* node, bool negative,
			JsonOperationResult* result)
		{
			var digitCount = default(TUnits).GetNumberLength(data, index, length - index, negative);

			if (digitCount == 0)
			{
				JsonOperationResult.InvalidNumberDeclaration(index, out *result);
				return -1;
			}

			if (node->HasAnyBound && ValidateWholeBounds(data, index, digitCount, node, negative, result) == false)
				return -1;

			return index + digitCount;
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static bool ValidateWholeBounds(byte* data, int start, int digitCount, RuntimeJsonSchemaNode* node,
			bool negative, JsonOperationResult* result)
		{
			var magnitude = default(TUnits).ParseDigits(data, start, digitCount);
			var value = negative ? -magnitude : magnitude;
			var end = start + digitCount;

			if (node->HasMinBound && value < node->MinLong)
			{
				JsonOperationResult.WholeNumberIsTooSmall(end, node->MinLong, out *result);
				return false;
			}

			if (node->HasMaxBound && value > node->MaxLong)
			{
				JsonOperationResult.WholeNumberIsTooLarge(end, node->MaxLong, out *result);
				return false;
			}

			return true;
		}

		/// <summary>A decimal number at <paramref name="index"/>, sign already consumed.</summary>
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static int ParseDecimal(byte* data, int length, int index, RuntimeJsonSchemaNode* node, bool negative,
			JsonOperationResult* result)
		{
			if (default(TUnits).ParseDecimalNumber(data, length, ref index, ref *result, out var wholeRange,
				    out var fractionRange, out var exponentRange) == false)
				return -1;

			// Any exponent longer than 3 digits would overflow into an infinity (|max| ~ 1.7976931348623157E+308)
			if (exponentRange.length > 3)
			{
				JsonOperationResult.DecimalNumberOverflow(index, out *result);
				return -1;
			}

			if (wholeRange.length <= 309 && (node->HasMinBound | node->HasMaxBound) == false)
				return index;

			// More than 309 whole digits inevitably overflows into an infinity
			double value;

			if (wholeRange.length > 309)
				value = negative ? double.NegativeInfinity : double.PositiveInfinity;
			else
			{
				value = default(TUnits).ParseFloat64(data, wholeRange, fractionRange, exponentRange);

				if (negative)
					value = -value;
			}

			return ValidateDecimalRange(index, node, value, result) ? index : -1;
		}

		private static bool ValidateDecimalRange(int end, RuntimeJsonSchemaNode* node, double value,
			JsonOperationResult* result)
		{
			// Relative tolerance for decimal comparisons (14 decimal places of safety)
			const double RelativeTolerance = 1e-14;

			if (node->HasMinBound)
			{
				// Scale the epsilon by the magnitude of the numbers being compared
				var margin = math.max(math.abs(value), math.abs(node->MinDouble)) * RelativeTolerance;

				if (value < node->MinDouble - margin)
				{
					JsonOperationResult.DecimalNumberIsTooSmall(end, node->MinDouble, out *result);
					return false;
				}
			}

			if (node->HasMaxBound)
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
		/// Reads the key whose opening quote is at <paramref name="index"/>, hashing it during the identifier scan
		/// (FNV-1a over the code units; keys are ASCII here, so it equals the schema's UTF-8 hash). Returns the index
		/// after the closing quote, or -1.
		/// </summary>
		public static int ExtractKey(byte* data, int length, int index, JsonOperationResult* result, out int hash)
		{
			var units = default(TUnits);
			hash = 0;

			// Skip the opening quote
			index++;

			if (index >= length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingKey(index, out *result);
				return -1;
			}

			var c = units.Load(data, index);

			if (JsonScanner<TUnits>.IsLetter(c) == false && c != '_')
			{
				JsonOperationResult.InvalidValueToken(index, (char)c, out *result);
				return -1;
			}

			var fnv = (StringUtils.FNV64Offset ^ (ulong)c) * StringUtils.FNV64Prime;
			index++;

			while (index < length)
			{
				c = units.Load(data, index);

				if (JsonScanner<TUnits>.IsLetter(c) || JsonScanner<TUnits>.IsDigit(c) || c == '_')
				{
					fnv = (fnv ^ (ulong)c) * StringUtils.FNV64Prime;
					index++;
					continue;
				}

				if (c != '"')
				{
					JsonOperationResult.InvalidValueToken(index, (char)c, out *result);
					return -1;
				}

				hash = (int)fnv;

				// Skip the closing quote
				return index + 1;
			}

			JsonOperationResult.UnexpectedEndWhileParsingKey(index, out *result);
			return -1;
		}

		/// <summary>Index of the schema property with this key hash, or -1.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int FindProperty(RuntimeJsonSchemaProperty* properties, int count, int hash)
		{
			for (var i = 0; i < count; i++)
			{
				if (properties[i].Equals(hash))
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

		#endregion
	}
}
