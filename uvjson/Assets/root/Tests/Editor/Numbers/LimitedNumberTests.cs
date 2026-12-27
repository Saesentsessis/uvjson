using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using Random = System.Random;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// <c>#number</c> with limits against <see cref="BigInteger"/>. Every number is the last of its document (read a unit at a time) and has
	/// more after it (read as a window), in a short document (single-pass) and a long one (two-stage), as UTF-8 and UTF-16.
	/// </summary>
	public class LimitedNumberTests
	{
		// None: not set
		private static readonly (long? Min, long? Max)[] Limits =
		{
			(0, 100), (-100, 100), (-7, -7), (1, null), (null, -1), (0, null), (null, 0), (int.MinValue, int.MaxValue), (0, uint.MaxValue),
			(long.MinValue, long.MaxValue), (long.MinValue, null), (null, long.MaxValue), (long.MinValue, -1), (long.MinValue, long.MinValue),
			(long.MaxValue, long.MaxValue), (-1, long.MaxValue), (99999999, 1000000000), (-10000000000000000, 9999999999999999), (null, null)
		};

		private static readonly string[] Prefixes = { "[", new string(' ', 150) + "[" };
		private static readonly string[] Suffixes = { "]", "]" + new string(' ', 30) };

		[Test]
		public void MatchesBigInteger([ValueSource(nameof(Limits))] (long? Min, long? Max) limits)
		{
			using var schema = TestUtils.CompileSchema($"[ {Declaration(limits.Min, limits.Max)} ]");
			AssertAll(schema, limits.Min, limits.Max);
		}

		/// <summary>The validators compare with both limits without looking at which of them are set.</summary>
		[Test]
		public void LimitsThatAreNotSet_AreTheEndsOfLong([ValueSource(nameof(Limits))] (long? Min, long? Max) limits)
		{
			using var schema = TestUtils.CompileSchema(Declaration(limits.Min, limits.Max));
			var node = schema.Nodes[schema.Nodes.Length - 1];

			Assert.AreEqual((limits.Min.HasValue, limits.Max.HasValue), (node.HasMinBound, node.HasMaxBound));
			Assert.AreEqual((limits.Min ?? long.MinValue, limits.Max ?? long.MaxValue), (node.MinLong, node.MaxLong));
		}

		private static string Declaration(long? min, long? max)
		{
			var limits = new List<string>();

			if (min.HasValue)
				limits.Add($"min: {min}");

			if (max.HasValue)
				limits.Add($"max: {max}");

			return limits.Count == 0 ? "#number" : $"#number({string.Join(", ", limits)})";
		}

		private static void AssertAll(in NativeJsonSchema schema, long? min, long? max)
		{
			foreach (var number in Numbers(min, max))
			{
				var expected = Expected(number, min, max, out var limit);

				foreach (var prefix in Prefixes)
				foreach (var suffix in Suffixes)
				for (var encoding = 0; encoding < 2; encoding++)
				{
					var json = prefix + number + suffix;
					var result = Validate(schema, json, encoding == 1);

					if (result.ErrorCode != expected)
						Assert.Fail($"'{number}' in {json.Length} units, UTF-{8 << encoding}: {result.ErrorCode}, expected {expected}");

					if (expected is JsonOperationError.WholeNumberIsTooSmall or JsonOperationError.WholeNumberIsTooLarge)
					{
						Assert.AreEqual(limit, (long)result.ErrorMetadata, number);
						Assert.AreEqual(prefix.Length, result.CharacterIndex, number);
						Assert.AreEqual(number.Length, result.TokenLength, number);
					}
				}
			}
		}

		private static JsonOperationResult Validate(in NativeJsonSchema schema, string json, bool isUtf16)
		{
			var context = JsonValidationContext.ForSchema(schema.AsView(), 8, Allocator.Persistent);

			try
			{
				JsonOperationResult result;

				if (isUtf16)
					JsonValidator.ValidateSchemaUtf16(json, schema.AsView(), default, ref context, out result);
				else
					JsonValidator.ValidateSchemaUtf8(System.Text.Encoding.UTF8.GetBytes(json), schema.AsView(), default, ref context, out result);

				return result;
			}
			finally
			{
				context.Dispose();
			}
		}

		private static JsonOperationError Expected(string number, long? min, long? max, out long limit)
		{
			var digits = number.TrimStart('-');
			limit = 0;

			if (digits.Length == 0 || digits[0] is < '0' or > '9')
				return JsonOperationError.InvalidIntegerPart;

			if (digits.Length > 1 && digits[0] == '0')
				return JsonOperationError.LeadingZero;

			var value = BigInteger.Parse(number);

			if (value < long.MinValue || value > long.MaxValue)
				return JsonOperationError.WholeNumberIsOutOfBounds;

			if (value < min)
			{
				limit = min.Value;
				return JsonOperationError.WholeNumberIsTooSmall;
			}

			if (value > max)
			{
				limit = max.Value;
				return JsonOperationError.WholeNumberIsTooLarge;
			}

			return JsonOperationError.None;
		}

		private static IEnumerable<string> Numbers(long? min, long? max)
		{
			foreach (var number in new[] { "0", "-0", "00", "-00", "01", "-01", "-", "-x", "-]", "0000000000000000000000", "-012345678901234567890" })
				yield return number;

			// Next to the limits, the ends of long and ulong, and every number of digits
			var centers = new List<BigInteger> { 0, long.MinValue, long.MaxValue, ulong.MaxValue, -(BigInteger)ulong.MaxValue, min ?? 0, max ?? 0 };
			centers.AddRange(Enumerable.Range(1, 23).Select(digits => BigInteger.Pow(10, digits)));

			foreach (var center in centers)
			{
				for (var i = -2; i <= 2; i++)
				{
					yield return (center + i).ToString();
					yield return (-center + i).ToString();
				}
			}

			var random = new Random(21);

			for (var i = 0; i < 300; i++)
			{
				yield return (random.Next(2) == 0 ? "-" : "") + (char)random.Next('1', '9' + 1) +
				             string.Concat(Enumerable.Range(0, random.Next(21)).Select(_ => (char)random.Next('0', '9' + 1)));
			}
		}
	}
}
