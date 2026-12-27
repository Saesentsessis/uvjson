using System;
using System.Globalization;
using System.Reflection;
using Saesentsessis.Json.Schema.Attributes;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema.CSharp
{
	internal sealed partial class JsonUtilityTypeReader
	{
		/// <summary>
		/// The largest double that becomes a finite float, not <see cref="float.MaxValue"/>: others write that one as 3.4028235E+38, which is
		/// above it. A little less than the real border, because the validators allow a difference of 1e-14.
		/// </summary>
		private const double LargestFloat = 3.4028235677973e38;

		/// <summary>Whether the attributes with limits fit the type of the value.</summary>
		private bool CheckAttributes(Type type, FieldInfo field, string path, bool isElement)
		{
			var isNumber = (type.IsPrimitive || type.IsEnum) && type != typeof(bool);
			var isValid = true;

			// Unity's own attributes do nothing on other types either
			if (isNumber == false && field.IsDefined(typeof(JsonRangeAttribute), false))
			{
				AddError(path, "[JsonRange] is for numbers.");
				isValid = false;
			}

			if (type != typeof(string) && field.IsDefined(typeof(JsonLengthAttribute), false))
			{
				AddError(path, "[JsonLength] is for strings.");
				isValid = false;
			}

			if (isElement == false && field.IsDefined(typeof(JsonUniqueAttribute), false))
			{
				AddError(path, "[JsonUnique] is for lists.");
				isValid = false;
			}

			return isValid;
		}

		private JsonTypeNode ReadString(FieldInfo field, string path)
		{
			var length = field?.GetCustomAttribute<JsonLengthAttribute>();

			if (length == null)
				return new JsonValueNode("#string(empty: true)");

			if (length.Min < 0 || length.Max < length.Min)
			{
				AddError(path, $"[JsonLength] can't be from {length.Min} to {length.Max}.");
				return null;
			}

			var max = length.Max == int.MaxValue ? null : length.Max.ToString(CultureInfo.InvariantCulture);

			if (length.Min > 0)
				return new JsonValueNode(JsonSchemaTextWriter.TagWithLimits("#string", length.Min.ToString(CultureInfo.InvariantCulture), max));

			return new JsonValueNode(max == null ? "#string(empty: true)" : $"#string(empty: true, max: {max})");
		}

		#region Whole numbers

		private JsonTypeNode ReadWholeNumber(Type type, FieldInfo field, string path)
		{
			var (typeMin, typeMax) = WholeLimitsOf(type);
			var (min, max) = (typeMin, typeMax);

			if (field?.GetCustomAttribute<JsonRangeAttribute>() is { } range)
			{
				if (TryGetWholeLimits(range, out min, out max) == false)
				{
					AddError(path, $"the limits of a whole number have to be whole, and fit in a long or ulong: {Describe(range)}.");
					return null;
				}

				if (min < typeMin || max > typeMax)
				{
					AddError(path, $"{Describe(range)} is wider than {NameOf(type)}, which is from {typeMin} to {typeMax}.");
					return null;
				}
			}
			else if (field != null && TryGetUnityLimits(field, out var unityMin, out var unityMax, out var description))
			{
				// They are floats, which can't hold int.MaxValue: only what is wider than its nearest float is wider than the type
				if (IsWithin(unityMin, typeMin, typeMax) == false || IsWithin(unityMax, typeMin, typeMax) == false)
				{
					AddError(path, $"{description} is wider than {NameOf(type)}, which is from {typeMin} to {typeMax}.");
					return null;
				}

				min = ToWhole(Math.Ceiling(unityMin), typeMin, typeMax);
				max = ToWhole(Math.Floor(unityMax), typeMin, typeMax);
			}

			if (min > max)
			{
				AddError(path, $"no whole number is from {min} to {max}.");
				return null;
			}

			// The limits of a long are those of #number, and a higher one has to be there
			return new JsonValueNode(JsonSchemaTextWriter.TagWithLimits("#number",
				min == long.MinValue ? null : min.ToString(CultureInfo.InvariantCulture),
				max == long.MaxValue ? null : max.ToString(CultureInfo.InvariantCulture)));

			// Infinity stands for a limit that isn't there
			static bool IsWithin(double limit, decimal typeMin, decimal typeMax)
			{
				return double.IsInfinity(limit) || (limit >= (float)typeMin && limit <= (float)typeMax);
			}

			static decimal ToWhole(double limit, decimal typeMin, decimal typeMax)
			{
				return limit <= (double)typeMin ? typeMin : limit >= (double)typeMax ? typeMax : ExactDecimal(limit);
			}
		}

		// Every long and every ulong is a decimal
		private static (decimal Min, decimal Max) WholeLimitsOf(Type type)
		{
			return Type.GetTypeCode(type) switch
			{
				TypeCode.SByte => (sbyte.MinValue, sbyte.MaxValue),
				TypeCode.Byte => (byte.MinValue, byte.MaxValue),
				TypeCode.Int16 => (short.MinValue, short.MaxValue),
				TypeCode.UInt16 => (ushort.MinValue, ushort.MaxValue),
				TypeCode.Char => (char.MinValue, char.MaxValue),
				TypeCode.Int32 => (int.MinValue, int.MaxValue),
				TypeCode.UInt32 => (uint.MinValue, uint.MaxValue),
				TypeCode.Int64 => (long.MinValue, long.MaxValue),
				TypeCode.UInt64 => (ulong.MinValue, ulong.MaxValue),
				_ => throw new ArgumentOutOfRangeException(nameof(type))
			};
		}

		private static bool TryGetWholeLimits(JsonRangeAttribute range, out decimal min, out decimal max)
		{
			(min, max) = (range.WholeMin, range.WholeMax);

			if (range.IsWhole)
				return true;

			if (IsWhole(range.Min) == false || IsWhole(range.Max) == false)
				return false;

			(min, max) = (ExactDecimal(range.Min), ExactDecimal(range.Max));
			return true;

			// 2^64 is the first double that is too large
			static bool IsWhole(double value) => value >= long.MinValue && value < 18446744073709551616.0 && Math.Floor(value) == value;
		}

		// Of a whole number that a long or a ulong can hold: the conversion to decimal keeps only 15 digits
		private static decimal ExactDecimal(double value) => value < 0 ? (long)value : (ulong)value;

		#endregion

		#region Decimals

		private JsonTypeNode ReadDecimal(Type type, FieldInfo field, string path)
		{
			var isFloat = type == typeof(float);
			var typeMax = isFloat ? LargestFloat : double.MaxValue;
			var (min, max) = (-typeMax, typeMax);

			if (field?.GetCustomAttribute<JsonRangeAttribute>() is { } range)
			{
				if (double.IsNaN(range.Min) || double.IsNaN(range.Max) || range.Min < -typeMax || range.Max > typeMax)
				{
					AddError(path, $"{Describe(range)} is wider than {NameOf(type)}.");
					return null;
				}

				(min, max) = (range.Min, range.Max);
			}
			else if (field != null && TryGetUnityLimits(field, out var unityMin, out var unityMax, out _))
			{
				min = Math.Max(min, WithoutFloatNoise(unityMin));
				max = Math.Min(max, WithoutFloatNoise(unityMax));

				// A float in the attribute and the same one in a document may be written with all of its digits
				min = Math.Min(min, Math.Max(unityMin, -typeMax));
				max = Math.Max(max, Math.Min(unityMax, typeMax));
			}

			if (min > max)
			{
				AddError(path, $"no number is from {JsonSchemaTextWriter.Format(min)} to {JsonSchemaTextWriter.Format(max)}.");
				return null;
			}

			// A field that holds 0.3f is written as 0.30000001192092896, and has to fit in a limit of 0.3
			if (isFloat)
			{
				min = Math.Min(min, (float)min);
				max = Math.Max(max, (float)max);
			}

			return new JsonValueNode(JsonSchemaTextWriter.TagWithLimits("#decimal",
				min <= -double.MaxValue ? null : JsonSchemaTextWriter.Format(min),
				max >= double.MaxValue ? null : JsonSchemaTextWriter.Format(max)));
		}

		// The decimal number that was meant: 0.1 for 0.1f, and not 0.10000000149011612
		private static double WithoutFloatNoise(double value)
		{
			return double.IsInfinity(value)
				? value
				: double.Parse(((float)value).ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
		}

		#endregion

		#region Attributes

		private static bool TryGetUnityLimits(FieldInfo field, out double min, out double max, out string description)
		{
			(min, max) = (double.NegativeInfinity, double.PositiveInfinity);
			description = null;

			if (field.GetCustomAttribute<RangeAttribute>() is { } range)
			{
				(min, max) = (range.min, range.max);
				description = $"[Range({range.min.ToString(CultureInfo.InvariantCulture)}, {range.max.ToString(CultureInfo.InvariantCulture)})]";
			}

			if (field.GetCustomAttribute<MinAttribute>() is { } minimum)
			{
				min = Math.Max(min, minimum.min);
				description ??= $"[Min({minimum.min.ToString(CultureInfo.InvariantCulture)})]";
			}

			return description != null;
		}

		private static string Describe(JsonRangeAttribute range)
		{
			return range.IsWhole
				? $"[JsonRange({range.WholeMin}, {range.WholeMax})]"
				: $"[JsonRange({JsonSchemaTextWriter.Format(range.Min)}, {JsonSchemaTextWriter.Format(range.Max)})]";
		}

		#endregion
	}
}
