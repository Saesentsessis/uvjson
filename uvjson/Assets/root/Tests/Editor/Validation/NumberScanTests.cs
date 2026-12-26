using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Saesentsessis.Json.Schema.Validation.Core.Validators;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEngine;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// The windowed number scan: <see cref="DigitClassifier"/> on each instruction set against a unit-by-unit
	/// reference, and <see cref="JsonScanner{TUnits}.SkipNumberWindow"/> and the <see cref="JsonScanner{TUnits}.SkipNumber"/>
	/// dispatch (Burst) against the scalar scan (managed): the same end, error code, index and metadata, in UTF-8
	/// and UTF-16, for valid and broken numbers of every length around the window's 32 units.
	/// </summary>
	public unsafe class NumberScanTests
	{
		public enum DigitPath
		{
			Dispatch,
			Avx2,
			Sse2
		}

		public enum ScanPath
		{
			Window,
			Dispatch
		}

		private const int Window = DigitClassifier.WindowUnits;

		#region Digit masks

		[Test]
		public void DigitMask_MatchesReference([Values] DigitPath path, [Values(false, true)] bool utf16)
		{
			var random = new System.Random(20261201);
			var windows = new List<ushort[]>();

			// Every unit value at every lane, among digits (UTF-8: every byte value)
			var limit = utf16 ? 65536 : 256;

			for (var value = 0; value < limit; value++)
			{
				var window = Enumerable.Repeat((ushort)'5', Window).ToArray();
				window[value % Window] = (ushort)value;
				windows.Add(window);
			}

			// Random windows over digits and near misses
			ushort[] alphabet = utf16
				? new ushort[] { 0x2F, 0x30, 0x35, 0x39, 0x3A, 0x2E, 0x65, 0x130, 0x139, 0xFF10, 0x8030, 0x8039, 0x7FD0, 0x0661 }
				: new ushort[] { 0x2F, 0x30, 0x35, 0x39, 0x3A, 0x2E, 0x65, 0xB0, 0xB9, 0xF0, 0x80, 0xFF };

			for (var i = 0; i < 2000; i++)
				windows.Add(Enumerable.Range(0, Window).Select(_ => alphabet[random.Next(alphabet.Length)]).ToArray());

			var count = windows.Count;
			var bytesPerUnit = utf16 ? 2 : 1;
			var data = new byte[count * Window * bytesPerUnit];

			for (var w = 0; w < count; w++)
			for (var u = 0; u < Window; u++)
			{
				var offset = (w * Window + u) * bytesPerUnit;
				data[offset] = (byte)windows[w][u];

				if (utf16)
					data[offset + 1] = (byte)(windows[w][u] >> 8);
			}

			var masks = new uint[count];
			var state = new int[2];

			fixed (byte* dataPtr = data)
			fixed (uint* masksPtr = masks)
			fixed (int* statePtr = state)
			{
				new DigitJob
				{
					Data = dataPtr,
					Count = count,
					Utf16 = utf16,
					Path = path,
					Masks = masksPtr,
					State = statePtr
				}.Run();
			}

			Assert.AreEqual(0, state[0], "Ran as managed code: is Burst enabled?");

			if (state[1] == 0)
				Assert.Ignore($"{path} is unavailable on this machine.");

			for (var w = 0; w < count; w++)
			{
				var expected = 0u;

				for (var u = 0; u < Window; u++)
				{
					var unit = windows[w][u];
					var isDigit = utf16 ? unit is >= 0x30 and <= 0x39 : (byte)unit is >= 0x30 and <= 0x39;

					if (isDigit)
						expected |= 1u << u;
				}

				if (expected != masks[w])
					Assert.Fail($"window {w} ({string.Join(" ", windows[w].Select(x => x.ToString("X")))}): " +
					            $"expected {expected:X8}, got {masks[w]:X8}");
			}
		}

		[BurstCompile(CompileSynchronously = true)]
		private struct DigitJob : IJob
		{
			[NativeDisableUnsafePtrRestriction] public byte* Data;
			public int Count;
			public bool Utf16;
			public DigitPath Path;
			[NativeDisableUnsafePtrRestriction] public uint* Masks;

			// [0]: ran managed; [1]: the path is available
			[NativeDisableUnsafePtrRestriction] public int* State;

			public void Execute()
			{
				MarkManaged();

				for (var w = 0; w < Count; w++)
				{
					var units = Data + w * Window * (Utf16 ? 2 : 1);
					var mask = 0u;
					var available = true;

					switch (Path)
					{
						case DigitPath.Avx2:
							available = Utf16
								? DigitClassifier.Utf16Avx2((ushort*)units, out mask)
								: DigitClassifier.Utf8Avx2(units, out mask);
							break;
						case DigitPath.Sse2:
							available = Utf16
								? DigitClassifier.Utf16Sse2((ushort*)units, out mask)
								: DigitClassifier.Utf8Sse2(units, out mask);
							break;
						default:
							mask = Utf16 ? DigitClassifier.Utf16((ushort*)units) : DigitClassifier.Utf8(units);
							break;
					}

					Masks[w] = mask;
					State[1] = available ? 1 : 0;
				}
			}

			[BurstDiscard]
			private void MarkManaged() => State[0] = 1;
		}

		#endregion

		#region Number scan

		[Test]
		public void SkipNumber_MatchesScalarScan([Values] ScanPath path, [Values(false, true)] bool utf16)
		{
			var cases = NumberCases().ToList();

			// The window path alone needs a full window after the number's start
			if (path == ScanPath.Window)
				cases = cases.Where(text => text.Length >= Window).ToList();

			var bytesPerUnit = utf16 ? 2 : 1;
			var encoded = cases.Select(text => utf16 ? Encoding.Unicode.GetBytes(text) : Encoding.UTF8.GetBytes(text))
				.ToList();

			var starts = new int[cases.Count];
			var lengths = new int[cases.Count];
			var total = 0;

			for (var i = 0; i < cases.Count; i++)
			{
				starts[i] = total;
				lengths[i] = encoded[i].Length / bytesPerUnit;
				total += encoded[i].Length;
			}

			var data = new byte[total];

			for (var i = 0; i < cases.Count; i++)
				Buffer.BlockCopy(encoded[i], 0, data, starts[i], encoded[i].Length);

			var ends = new int[cases.Count];
			var results = new JsonOperationResult[cases.Count];
			var ranManaged = new int[1];

			fixed (byte* dataPtr = data)
			fixed (int* startsPtr = starts)
			fixed (int* lengthsPtr = lengths)
			fixed (int* endsPtr = ends)
			fixed (JsonOperationResult* resultsPtr = results)
			fixed (int* ranManagedPtr = ranManaged)
			{
				new ScanJob
				{
					Data = dataPtr,
					Starts = startsPtr,
					Lengths = lengthsPtr,
					Count = cases.Count,
					Utf16 = utf16,
					Path = path,
					Ends = endsPtr,
					Results = resultsPtr,
					RanManaged = ranManagedPtr
				}.Run();

				Assert.AreEqual(0, ranManaged[0], "Ran as managed code: is Burst enabled?");

				for (var i = 0; i < cases.Count; i++)
				{
					var expectedResult = JsonOperationResult.Succeeded;
					var units = dataPtr + starts[i];
					var expectedEnd = utf16
						? JsonScanner<Utf16CodeUnits>.SkipNumberScalar(units, lengths[i], 0, &expectedResult)
						: JsonScanner<Utf8CodeUnits>.SkipNumberScalar(units, lengths[i], 0, &expectedResult);

					var actual = results[i];
					var context = $"case {i}: '{cases[i]}' ({lengths[i]} units)";

					Assert.AreEqual(expectedEnd, ends[i], context);
					Assert.AreEqual(expectedResult.ErrorCode, actual.ErrorCode, context);
					Assert.AreEqual(expectedResult.CharacterIndex, actual.CharacterIndex, context);
					Assert.AreEqual(expectedResult.ErrorMetadata, actual.ErrorMetadata, context);
					Assert.AreEqual(expectedResult.TokenLength, actual.TokenLength, context);
				}
			}

			// Both verdicts occur, so the generator can't have degenerated
			Assert.That(ends.Count(end => end >= 0), Is.GreaterThan(cases.Count / 10));
			Assert.That(ends.Count(end => end < 0), Is.GreaterThan(cases.Count / 10));
		}

		/// <summary>
		/// <see cref="JsonScanner{TUnits}.ScanDecimalWindow"/> (Burst) against the scalar decimal scan (managed): the same
		/// end and parts, or -1 only where it may give up: an invalid number, or one that doesn't end inside the window.
		/// </summary>
		[Test]
		public void ScanDecimalWindow_MatchesScalarScan([Values(false, true)] bool utf16)
		{
			// The sign is consumed before a decimal is scanned
			var cases = NumberCases().Select(text => text.TrimStart('-'))
				.Where(text => text.Length > 0)
				.Select(text => text.PadRight(Window))
				.ToList();

			var bytesPerUnit = utf16 ? 2 : 1;
			var starts = new int[cases.Count];
			var encoded = new List<byte>();

			for (var i = 0; i < cases.Count; i++)
			{
				starts[i] = encoded.Count;
				encoded.AddRange(utf16 ? Encoding.Unicode.GetBytes(cases[i]) : Encoding.UTF8.GetBytes(cases[i]));
			}

			var data = encoded.ToArray();
			var ends = new int[cases.Count];
			var parts = new JsonDecimalParts[cases.Count];
			var state = new int[2];
			var taken = 0;

			fixed (byte* dataPtr = data)
			fixed (int* startsPtr = starts)
			fixed (int* endsPtr = ends)
			fixed (JsonDecimalParts* partsPtr = parts)
			fixed (int* statePtr = state)
			{
				new DecimalScanJob
				{
					Data = dataPtr,
					Starts = startsPtr,
					Count = cases.Count,
					Utf16 = utf16,
					Ends = endsPtr,
					Parts = partsPtr,
					RanManaged = statePtr
				}.Run();

				Assert.AreEqual(0, state[0], "Ran as managed code: is Burst enabled?");

				for (var i = 0; i < cases.Count; i++)
				{
					var units = dataPtr + starts[i];
					var length = ((i + 1 < cases.Count ? starts[i + 1] : data.Length) - starts[i]) / bytesPerUnit;
					var end = 0;
					var result = JsonOperationResult.Succeeded;
					RangeInt whole, fraction, exponent;
					var valid = utf16
						? NumberParsingUtils.ParseDecimalNumber((char*)units, length, ref end, ref result, out whole,
							out fraction, out exponent)
						: NumberParsingUtils.ParseDecimalNumber(units, length, ref end, ref result, out whole, out fraction,
							out exponent);

					var context = $"case {i}: '{cases[i]}'";

					if (valid == false || end >= Window)
					{
						Assert.AreEqual(-1, ends[i], context);
						continue;
					}

					taken++;
					Assert.AreEqual(end, ends[i], context);
					Assert.AreEqual(whole, parts[i].Whole, context);
					Assert.AreEqual(fraction, parts[i].Fraction, context);
					Assert.AreEqual(exponent, parts[i].Exponent, context);
				}
			}

			Assert.That(taken, Is.GreaterThan(cases.Count / 10));
		}

		[BurstCompile(CompileSynchronously = true)]
		private struct DecimalScanJob : IJob
		{
			[NativeDisableUnsafePtrRestriction] public byte* Data;
			[NativeDisableUnsafePtrRestriction] public int* Starts;
			public int Count;
			public bool Utf16;
			[NativeDisableUnsafePtrRestriction] public int* Ends;
			[NativeDisableUnsafePtrRestriction] public JsonDecimalParts* Parts;
			[NativeDisableUnsafePtrRestriction] public int* RanManaged;

			public void Execute()
			{
				MarkManaged();

				for (var i = 0; i < Count; i++)
					Ends[i] = Utf16
						? JsonScanner<Utf16CodeUnits>.ScanDecimalWindow(Data + Starts[i], 0, out Parts[i])
						: JsonScanner<Utf8CodeUnits>.ScanDecimalWindow(Data + Starts[i], 0, out Parts[i]);
			}

			[BurstDiscard]
			private void MarkManaged() => *RanManaged = 1;
		}

		// Numbers (valid and broken) followed by a terminator and padding, so the input ends anywhere from inside the
		// number to well past the window
		private static IEnumerable<string> NumberCases()
		{
			var random = new System.Random(20261201);
			var quote = ((char)34).ToString();

			string Digits(int count) =>
				new string(Enumerable.Range(0, count).Select(_ => (char)('0' + random.Next(10))).ToArray());

			string[] signs = { "", "-" };
			string[] terminators =
			{
				"", ",", "]", "}", " ", "x", ".", "e", "-", "+", quote, ((char)0x0661).ToString(),
				((char)0xFF10).ToString(), ((char)0x130).ToString(), ((char)0xE9).ToString()
			};

			string Integer()
			{
				switch (random.Next(6))
				{
					case 0: return "0";
					case 1: return "0" + Digits(1 + random.Next(3));
					case 2: return "";
					default: return (char)('1' + random.Next(9)) + Digits(random.Next(40));
				}
			}

			string Fraction()
			{
				switch (random.Next(4))
				{
					case 0: return "";
					case 1: return ".";
					default: return "." + Digits(1 + random.Next(36));
				}
			}

			string Exponent()
			{
				var marker = random.Next(2) == 0 ? "e" : "E";
				var sign = new[] { "", "+", "-" }[random.Next(3)];

				switch (random.Next(4))
				{
					case 0: return "";
					case 1: return marker + sign;
					default: return marker + sign + Digits(1 + random.Next(34));
				}
			}

			for (var i = 0; i < 6000; i++)
			{
				var number = signs[random.Next(2)] + Integer() + Fraction() + Exponent();

				// SkipNumber is only called on '-' or a digit
				if (number.Length == 0 || (number[0] != '-' && char.IsDigit(number[0]) == false))
					number = "7" + number;

				var text = number + terminators[random.Next(terminators.Length)];

				// Pad to a random length around the window; or cut the input short inside the number
				if (random.Next(8) == 0)
					text = text.Substring(0, 1 + random.Next(text.Length));
				else
					text += new string(' ', random.Next(Window + 8));

				yield return text;
			}

			// Every digit count across the window boundary, as integers, fractions and exponents, exactly filling the
			// input or followed by one more unit
			for (var n = 1; n <= Window + 3; n++)
			{
				var digits = "9" + Digits(n - 1);

				foreach (var number in new[] { digits, "-" + digits, "1." + digits, "1e" + digits, "1.5e-" + digits })
				{
					yield return number;
					yield return number + ",";
					yield return number + new string(' ', Window);
				}
			}
		}

		[BurstCompile(CompileSynchronously = true)]
		private struct ScanJob : IJob
		{
			[NativeDisableUnsafePtrRestriction] public byte* Data;
			[NativeDisableUnsafePtrRestriction] public int* Starts;
			[NativeDisableUnsafePtrRestriction] public int* Lengths;
			public int Count;
			public bool Utf16;
			public ScanPath Path;
			[NativeDisableUnsafePtrRestriction] public int* Ends;
			[NativeDisableUnsafePtrRestriction] public JsonOperationResult* Results;
			[NativeDisableUnsafePtrRestriction] public int* RanManaged;

			public void Execute()
			{
				MarkManaged();

				for (var i = 0; i < Count; i++)
				{
					var result = JsonOperationResult.Succeeded;
					var units = Data + Starts[i];

					Ends[i] = Utf16
						? Scan<Utf16CodeUnits>(units, Lengths[i], &result)
						: Scan<Utf8CodeUnits>(units, Lengths[i], &result);
					Results[i] = result;
				}
			}

			private int Scan<TUnits>(byte* units, int length, JsonOperationResult* result)
				where TUnits : struct, ICodeUnits
			{
				return Path == ScanPath.Window
					? JsonScanner<TUnits>.SkipNumberWindow(units, length, 0, result)
					: JsonScanner<TUnits>.SkipNumber(units, length, 0, result);
			}

			[BurstDiscard]
			private void MarkManaged() => *RanManaged = 1;
		}

		#endregion
	}
}
