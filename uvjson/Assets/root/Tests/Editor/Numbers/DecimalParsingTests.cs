using System;
using System.Globalization;
using System.Numerics;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// <see cref="NumberParsingUtils.ParseFloat64(byte*, UnityEngine.RangeInt, UnityEngine.RangeInt, UnityEngine.RangeInt)"/>
	/// against the correctly rounded double (exact rational arithmetic; Mono's <c>double.Parse</c> isn't always
	/// correctly rounded). With at most 15 significant digits the digits accumulate exactly, so a total decimal
	/// exponent within 22 either way is one correctly rounded operation and must match bit for bit; beyond that it
	/// goes through math.pow and stays within a relative 1e-15.
	/// </summary>
	public unsafe class DecimalParsingTests
	{
		[Test]
		public void ExactRange_MatchesDoubleParse([Values(false, true)] bool utf16)
		{
			var random = new Random(20261130);

			for (var i = 0; i < 20000; i++)
			{
				var text = RandomDecimal(random, out var totalExponent);

				if (totalExponent < -22 || totalExponent > 22)
					continue;

				var expected = NearestDouble(text);
				var actual = Parse(text, utf16);

				Assert.That(BitConverter.DoubleToInt64Bits(actual), Is.EqualTo(BitConverter.DoubleToInt64Bits(expected)),
					$"{text}: {actual:R} instead of {expected:R}");
			}
		}

		[Test]
		public void BeyondTheTable_StaysClose([Values(false, true)] bool utf16)
		{
			var random = new Random(20261201);

			for (var i = 0; i < 20000; i++)
			{
				var text = RandomDecimal(random, out _, 280);
				var expected = NearestDouble(text);
				var actual = Parse(text, utf16);

				if (expected == 0.0 || double.IsInfinity(expected))
					Assert.That(actual, Is.EqualTo(expected), text);
				else
					Assert.That(Math.Abs(actual - expected) / expected, Is.LessThanOrEqualTo(1e-15), $"{text}: {actual:R} instead of {expected:R}");
			}
		}

		/// <summary>
		/// 16 to 19 significant digits: rounded once to a double, then once by the scaling, so within one unit in the
		/// last place, and exactly the nearest double without a fraction or exponent.
		/// </summary>
		[Test]
		public void LongMantissa_RoundsOnceBeforeScaling([Values(false, true)] bool utf16)
		{
			var random = new Random(20261224);

			for (var i = 0; i < 20000; i++)
			{
				var digits = RandomDigits(random, 16 + random.Next(4));
				var integerDigits = 1 + random.Next(digits.Length);
				var text = integerDigits == digits.Length ? digits : digits.Substring(0, integerDigits) + "." + digits.Substring(integerDigits);
				var distance = Math.Abs(BitConverter.DoubleToInt64Bits(Parse(text, utf16)) - BitConverter.DoubleToInt64Bits(NearestDouble(text)));

				Assert.That(distance, Is.LessThanOrEqualTo(integerDigits == digits.Length ? 0 : 1), text);
			}
		}

		/// <summary>20 digits and more don't fit a 64-bit integer; leading zeros count as digits here.</summary>
		[Test]
		public void VeryLongMantissa_StaysClose([Values(false, true)] bool utf16)
		{
			var random = new Random(20261225);

			for (var i = 0; i < 5000; i++)
			{
				var digits = RandomDigits(random, 20 + random.Next(40));
				var integerDigits = 1 + random.Next(digits.Length);
				var text = random.Next(3) == 0
					? "0." + new string('0', random.Next(12)) + digits
					: digits.Substring(0, integerDigits) + "." + digits.Substring(integerDigits) + "0";
				var expected = NearestDouble(text);

				Assert.That(Math.Abs(Parse(text, utf16) - expected) / expected, Is.LessThanOrEqualTo(1e-15), text);
			}
		}

		[TestCase("0.0000000000000000012345", 1.2345e-18)]
		[TestCase("9999999999999999999", 1e19)]
		[TestCase("9223372036854775809", 9223372036854775808.0)]
		[TestCase("1e0001", 10.0)]
		[TestCase("1e-1000", 0.0)]
		[TestCase("1e-99999999999999999999", 0.0)]
		[TestCase("1e1000", double.PositiveInfinity)]
		[TestCase("1e99999999999999999999", double.PositiveInfinity)]
		[TestCase("1.7976931348623157e308", double.MaxValue)]
		[TestCase("179769313486231570000e288", double.MaxValue)]
		[TestCase("1.7976931348623158e308", double.MaxValue)]
		[TestCase("1.7976931348623159e308", double.PositiveInfinity)]
		[TestCase("1.8e308", double.PositiveInfinity)]
		[TestCase("1000000000000000000e-340", 1e-322)]
		[TestCase("0.00000000000000000000000000000000000000000000000001e350", 1e300)]
		[TestCase("0", 0.0)]
		[TestCase("0e999", 0.0)]
		[TestCase("0.000e-999", 0.0)]
		[TestCase("1e22", 1e22)]
		[TestCase("1e-22", 1e-22)]
		[TestCase("123456789012345e-22", 123456789012345e-22)]
		[TestCase("1.5e23", 1.5e23)]
		public void Edges(string text, double expected)
		{
			Assert.That(Parse(text, false), Is.EqualTo(expected));
			Assert.That(Parse(text, true), Is.EqualTo(expected));
		}

		[Test]
		public void HundredsOfDigits_CountTowardsTheMagnitude([Values(false, true)] bool utf16)
		{
			var zeros = new string('0', 320);

			Assert.That(Parse("1" + zeros, utf16), Is.EqualTo(double.PositiveInfinity));
			Assert.That(Parse("1" + zeros + "e-300", utf16), Is.EqualTo(1e20).Within(1e5));
			Assert.That(Parse("0." + zeros + "1e321", utf16), Is.EqualTo(1.0));
		}

		[Test]
		public void ZeroTimesHugeExponent_IsZeroNotNaN()
		{
			Assert.That(NumberParsingUtils.ScaleByPowerOfTen(0.0, 999), Is.EqualTo(0.0));
			Assert.That(NumberParsingUtils.ScaleByPowerOfTen(0.0, -999), Is.EqualTo(0.0));
			Assert.That(NumberParsingUtils.ScaleByPowerOfTen(3.0, 0), Is.EqualTo(3.0));
		}

		[TestCase("7956907.872248")]
		[TestCase("0.1")]
		[TestCase("123456789012345e-22")]
		[TestCase("9007199254740993")]
		public void Reference_RoundsCorrectly(string text)
		{
			// The reference itself, against C# literals (the compiler rounds them correctly; Mono's double.Parse is
			// off by one unit in the last place on 7956907.872248)
			var expected = text switch
			{
				"7956907.872248" => 7956907.872248,
				"0.1" => 0.1,
				"123456789012345e-22" => 123456789012345e-22,
				_ => 9007199254740993.0
			};

			Assert.That(NearestDouble(text), Is.EqualTo(expected));
		}

		/// <summary>
		/// The double nearest to the decimal <paramref name="text"/> (digits, optional point, optional exponent), ties
		/// to even, by exact rational arithmetic. Normal doubles only, which is all these tests produce.
		/// </summary>
		private static double NearestDouble(string text)
		{
			var exponentAt = text.IndexOfAny(new[] { 'e', 'E' });
			var mantissaText = exponentAt < 0 ? text : text.Substring(0, exponentAt);
			var exponent = exponentAt < 0 ? 0 : int.Parse(text.Substring(exponentAt + 1), CultureInfo.InvariantCulture);
			var point = mantissaText.IndexOf('.');

			if (point >= 0)
			{
				exponent -= mantissaText.Length - point - 1;
				mantissaText = mantissaText.Remove(point, 1);
			}

			var numerator = BigInteger.Parse(mantissaText, CultureInfo.InvariantCulture);
			var denominator = BigInteger.One;

			if (numerator.IsZero)
				return 0.0;

			if (exponent >= 0)
				numerator *= BigInteger.Pow(10, exponent);
			else
				denominator = BigInteger.Pow(10, -exponent);

			// Find the binary exponent that puts the quotient in [2^52, 2^53)
			var shift = (int)(BitLength(numerator) - BitLength(denominator)) - 53;
			BigInteger quotient, remainder, divisor;

			while (true)
			{
				var scaledNumerator = shift < 0 ? numerator << -shift : numerator;
				divisor = shift > 0 ? denominator << shift : denominator;
				quotient = BigInteger.DivRem(scaledNumerator, divisor, out remainder);

				if (quotient >= (BigInteger.One << 53))
					shift++;
				else if (quotient < (BigInteger.One << 52))
					shift--;
				else
					break;
			}

			var twice = remainder * 2;
			if (twice > divisor || (twice == divisor && quotient.IsEven == false))
				quotient++;

			if (quotient == (BigInteger.One << 53))
			{
				quotient >>= 1;
				shift++;
			}

			// quotient < 2^53 is exact, and a power of two from its bit pattern scales it exactly
			return (double)(long)quotient * BitConverter.Int64BitsToDouble((long)(shift + 1023) << 52);
		}

		private static long BitLength(BigInteger value)
		{
			// Little-endian two's complement; a positive value may end with a zero sign byte
			var array = value.ToByteArray();
			var top = array.Length - 1;
			while (top > 0 && array[top] == 0)
				top--;

			var length = top * 8L;
			for (var b = array[top]; b != 0; b >>= 1)
				length++;

			return length;
		}

		private static string RandomDigits(Random random, int count)
		{
			var builder = new StringBuilder();
			builder.Append((char)('1' + random.Next(9)));

			while (builder.Length < count)
				builder.Append((char)('0' + random.Next(10)));

			return builder.ToString();
		}

		/// <summary>Up to 15 significant digits, a decimal point anywhere, and an optional exponent.</summary>
		private static string RandomDecimal(Random random, out int totalExponent, int exponentRange = 30)
		{
			var digits = random.Next(1, 16);
			var builder = new StringBuilder();

			builder.Append((char)('1' + random.Next(9)));
			for (var d = 1; d < digits; d++)
				builder.Append((char)('0' + random.Next(10)));

			var fractionDigits = random.Next(0, digits);
			var integerDigits = digits - fractionDigits;
			var text = builder.ToString();

			if (fractionDigits > 0)
				text = text.Substring(0, integerDigits) + "." + text.Substring(integerDigits);

			var exponent = 0;

			if (random.Next(3) != 0)
			{
				exponent = random.Next(-exponentRange, exponentRange + 1);
				text += (random.Next(2) == 0 ? "e" : "E") + (exponent < 0 ? "-" : random.Next(2) == 0 ? "+" : "") + Math.Abs(exponent);
			}

			totalExponent = exponent - fractionDigits;
			return text;
		}

		private static double Parse(string text, bool utf16)
		{
			var result = default(JsonOperationResult);
			var index = 0;

			if (utf16)
			{
				fixed (char* chars = text)
				{
					Assert.That(NumberParsingUtils.ParseDecimalNumber(chars, text.Length, ref index, ref result,
						out var whole, out var fraction, out var exponent), Is.True, text);
					return NumberParsingUtils.ParseFloat64(chars, whole, fraction, exponent);
				}
			}

			var bytes = Encoding.UTF8.GetBytes(text);

			fixed (byte* data = bytes)
			{
				Assert.That(NumberParsingUtils.ParseDecimalNumber(data, bytes.Length, ref index, ref result,
					out var whole, out var fraction, out var exponent), Is.True, text);
				return NumberParsingUtils.ParseFloat64(data, whole, fraction, exponent);
			}
		}
	}
}
