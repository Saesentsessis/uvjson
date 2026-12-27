using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary><see cref="JsonUnsignedNumbers{TUnits}"/> against <see cref="BigInteger"/>, with nothing readable after the text.</summary>
	public unsafe class UnsignedNumberTests
	{
		[BurstCompile]
		private struct ParseJob : IJob
		{
			[NativeDisableUnsafePtrRestriction] public byte* Text;
			[NativeDisableUnsafePtrRestriction] public ulong* Result;
			public int Length;
			public bool IsUtf16;

			public void Execute()
			{
				Result[0] = (ulong)Read(Text, Length, IsUtf16, out Result[1]);
			}
		}

		// The number of digits, or 0
		private static int Read(byte* text, int length, bool isUtf16, out ulong value)
		{
			int digits;

			var isValid = isUtf16
				? JsonUnsignedNumbers<Utf16CodeUnits>.TryRead(text, length, 0, out digits, out value)
				: JsonUnsignedNumbers<Utf8CodeUnits>.TryRead(text, length, 0, out digits, out value);

			return isValid ? digits : 0;
		}

		private static readonly string[] Edges =
		{
			"0", "9", "10", "9223372036854775807", "9223372036854775808", "9999999999999999999", "10000000000000000000", "18446744073709551614",
			"18446744073709551615", "18446744073709551616", "18446744073709551619", "18446744073709551620", "18446744073709551700",
			"18446744083709551615", "19446744073709551615", "19999999999999999999", "20000000000000000000", "28446744073709551615",
			"36893488147419103232", "99999999999999999999", "100000000000000000000", "184467440737095516150", "1844674407370955161500",
			"00", "01", "000000000000000000001", "012345678901234567890", "01234567890123456789"
		};

		// What can follow a number, and characters next to the digits
		private static readonly string[] Endings = { "", ",", "]", " ", "/", ":", ".5", "e3", "\u0660", "\uFF11", "\u0130", ",12345678901234567890", "/9999999999999999999" };

		[Test]
		public void MatchesBigInteger([Values(false, true)] bool isUtf16)
		{
			GuardedMemory.RequireSupport();

			using var memory = new GuardedMemory(256);
			var result = (ulong*)UnsafeUtility.Malloc(2 * sizeof(ulong), 8, Allocator.Persistent);

			try
			{
				foreach (var (digits, ending) in Texts())
				{
					var text = digits + ending;
					var bytes = Encoding.UTF8.GetBytes(text);
					var data = isUtf16 ? (byte*)memory.PlaceAtEnd(text) : memory.PlaceAtEnd(bytes);
					var length = isUtf16 ? text.Length : bytes.Length;
					var value = BigInteger.Parse(digits, CultureInfo.InvariantCulture);
					var expected = value > ulong.MaxValue || digits.Length > 1 && digits[0] == '0' ? 0 : digits.Length;

					new ParseJob { Text = data, Length = length, Result = result, IsUtf16 = isUtf16 }.Run();
					Check("Burst", (int)result[0], result[1]);

					var count = Read(data, length, isUtf16, out var managed);
					Check("managed", count, managed);

					void Check(string kind, int actual, ulong parsed)
					{
						if (actual != expected || (expected != 0 && parsed != value))
							Assert.Fail($"{kind}: '{text}' gave {actual} digits and {parsed}, expected {expected}");
					}
				}
			}
			finally
			{
				UnsafeUtility.Free(result, Allocator.Persistent);
			}
		}

		private static IEnumerable<(string Digits, string Ending)> Texts()
		{
			foreach (var digits in Edges)
			foreach (var ending in Endings)
				yield return (digits, ending);

			var random = new Random(20);

			// Every length up to 24, half of the longest ones close to 2^64
			for (var i = 0; i < 6000; i++)
			{
				var digits = random.Next(4) == 0
					? (ulong.MaxValue + new BigInteger(random.Next(-2000, 2000)) * BigInteger.Pow(10, random.Next(16))).ToString()
					: (char)random.Next('1', '9' + 1) + string.Concat(Enumerable.Range(0, random.Next(24)).Select(_ => (char)random.Next('0', '9' + 1)));

				yield return (digits, Endings[random.Next(Endings.Length)]);
			}
		}
	}
}
