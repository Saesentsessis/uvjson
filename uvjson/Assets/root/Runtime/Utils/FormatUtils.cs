using System;
using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Utils
{
	public static class FormatUtils
	{
		private const ulong NsPerSecond = 1_000_000_000UL;
		
		// Largest tick count for which (ticks * NsPerSecond) still fits in a ulong.
		private const ulong MaxFastTicks = ulong.MaxValue / NsPerSecond;
		
		// Stopwatch ticks per second (e.g. 1_000_000_000 on Linux/macOS, usually 10_000_000 on Windows).
		private static readonly ulong Frequency = (ulong)Stopwatch.Frequency;
		
		// Created once, so string.Create never allocates a delegate or closure.
		private static readonly SpanAction<char, TimeData> StringWriter = WriteToSpan;
		
		private static readonly string[] TimeLabels =
		{
			"ns",
			"us",
			"ms",
			"s"
		};
		
		private static readonly string[] SizeLabels = 
		{
			"B",
			"KB",
			"MB",
			"GB",
			"TB",
			"PB",
			"EB"
		};
		
		public static bool TryFormatTimeSpan(Span<char> span, TimeSpan timeSpan, out int charsWritten)
			=> TryFormatTicks(span, timeSpan.Ticks, out charsWritten);
		
		/// <summary>
		/// Formats Stopwatch ticks as "N ns" for values below 1 us, otherwise as "N.FF unit"
		/// (us, ms or s) with exactly two truncated fractional digits.
		/// Returns false (and charsWritten = 0) if ticks is negative or the span is too small.
		/// </summary>
		public static bool TryFormatTicks(Span<char> span, long ticks, out int charsWritten)
		{
			if (ticks < 0)
			{
				charsWritten = 0;
				return false;
			}
 
			TimeData data = Split((ulong)ticks);
 
			if ((uint)span.Length < (uint)data.Length)
			{
				charsWritten = 0;
				return false;
			}
 
			Write(span, in data);
			charsWritten = data.Length;
			return true;
		}

		/// <summary>
		/// Same output as <see cref="TryFormatTicks"/>, returned as a string. Allocates exactly one
		/// string (via string.Create) and nothing else.
		/// </summary>
		/// <exception cref="ArgumentOutOfRangeException">ticks is negative.</exception>
		public static string FormatTicks(long ticks)
		{
			if (ticks < 0)
				ThrowNegativeTicks(ticks);
 
			var parts = Split((ulong)ticks);
			return string.Create(parts.Length, parts, StringWriter);
		}
		
		public static bool TryFormatByteSize(Span<char> span, long byteSize, out int charsWritten)
		{
			charsWritten = 0;
			
			if (byteSize < 0)
				return false;
			
			var labelIndex = (63 - math.lzcnt((ulong)(byteSize | 1))) / 10;
			var shift = labelIndex * 10;
			var whole = (int)(byteSize >> shift); // always < 1024
			
			var digits = whole >= 1000 ? 4 : whole >= 100 ? 3 : whole >= 10 ? 2 : 1;
			var label = SizeLabels[labelIndex];
			var charCount = digits + 1 + label.Length;

			if (charCount > span.Length)
				return false;
			
			var fraction = -1;
			if (labelIndex > 0)
			{
				// Two fraction digits, truncated. Keep only the top 20 bits of the remainder so that
				// (remainder * 100) can never overflow
				var remainder = byteSize & ((1L << shift) - 1);
				var preShift = shift > 20 ? shift - 20 : 0;
				fraction = (int)(((remainder >> preShift) * 100) >> (shift - preShift));
				charCount += 3; // a dot ('.') + two digits
			}
			
			var value = whole;
			for (var i = digits - 1; i >= 0; i--)
			{
				span[i] = (char)('0' + value % 10);
				value /= 10;
			}

			var pos = digits;

			if (fraction >= 0)
			{
				span[pos++] = '.';
				span[pos++] = (char)('0' + fraction / 10);
				span[pos++] = (char)('0' + fraction % 10);
			}

			span[pos++] = ' ';
			for (var i = 0; i < label.Length; i++)
				span[pos + i] = label[i];
			
			charsWritten = charCount;
			return true;
		}

		public static string FormatByteSize(long byteSize)
		{
			if (byteSize < 0)
				return "#ERROR(size < 0)";

			var labelIndex = (63 - math.lzcnt((ulong)(byteSize | 1))) / 10;
			var shift = labelIndex * 10;
			var whole = (int)(byteSize >> shift); // always < 1024
			
			var digits = whole >= 1000 ? 4 : whole >= 100 ? 3 : whole >= 10 ? 2 : 1;
			var label = SizeLabels[labelIndex];
			var charCount = digits + 1 + label.Length;

			var fraction = -1;
			if (labelIndex > 0)
			{
				// Two fraction digits, truncated. Keep only the top 20 bits of the remainder so that
				// (remainder * 100) can never overflow
				var remainder = byteSize & ((1L << shift) - 1);
				var preShift = shift > 20 ? shift - 20 : 0;
				fraction = (int)(((remainder >> preShift) * 100) >> (shift - preShift));
				charCount += 3; // a dot ('.') + two digits
			}

			return string.Create(charCount, (label, whole, fraction, digits), static (span, state) =>
			{
				var value = state.whole;
				for (var i = state.digits - 1; i >= 0; i--)
				{
					span[i] = (char)('0' + value % 10);
					value /= 10;
				}

				var pos = state.digits;

				if (state.fraction >= 0)
				{
					span[pos++] = '.';
					span[pos++] = (char)('0' + state.fraction / 10);
					span[pos++] = (char)('0' + state.fraction % 10);
				}

				span[pos++] = ' ';
				for (var i = 0; i < state.label.Length; i++)
					span[pos + i] = state.label[i];
			});
		}
		
		private static TimeData Split(ulong t)
		{
			// Split into whole seconds + remaining nanoseconds (< 1e9) without overflowing.
			ulong sec;
			ulong remNs;
			if (t <= MaxFastTicks)
			{
				// Common case: one multiply, one division by Frequency.
				ulong totalNs = t * NsPerSecond / Frequency;
				sec = totalNs / NsPerSecond;
				remNs = totalNs - sec * NsPerSecond;
			}
			else
			{
				// Very long durations: split before scaling (rem < Frequency, so rem * 1e9 can't overflow
				// for any realistic Frequency).
				sec = t / Frequency;
				ulong rem = t - sec * Frequency;
				remNs = rem * NsPerSecond / Frequency;
			}
 
			if (sec != 0UL)
			{
				// >= 1 s: 1 hundredth of a second = 10_000_000 ns.
				return new TimeData(sec, (uint)(remNs / 10_000_000UL), 3, true);
			}
 
			if (remNs < 1_000UL)
			{
				// < 1000 ns: print as is, no fractional part.
				return new TimeData(remNs, 0U, 0, false);
			}
 
			if (remNs < 1_000_000UL)
			{
				// < 1 ms: 1 hundredth of a microsecond = 10 ns.
				return new TimeData(remNs / 1_000UL, (uint)((remNs % 1_000UL) / 10UL), 1, true);
			}
 
			// < 1 s: 1 hundredth of a millisecond = 10_000 ns.
			return new TimeData(remNs / 1_000_000UL, (uint)((remNs % 1_000_000UL) / 10_000UL), 2, true);
		}
		
		// dst must be at least parts.Length chars long.
		private static void Write(Span<char> dst, in TimeData timeData)
		{
			// Integer part, written back to front directly into its final slot.
			ulong whole = timeData.Whole;
			int p = timeData.Digits;
			do
			{
				dst[--p] = (char)('0' + (int)(whole % 10UL));
				whole /= 10UL;
			} while (whole != 0UL);
 
			int pos = timeData.Digits;
 
			if (timeData.HasFraction)
			{
				dst[pos++] = '.';
				dst[pos++] = (char)('0' + (int)(timeData.Frac / 10U));
				dst[pos++] = (char)('0' + (int)(timeData.Frac % 10U));
			}
 
			dst[pos++] = ' ';
 
			string label = TimeLabels[timeData.LabelIndex];
			for (int i = 0; i < label.Length; i++)
				dst[pos++] = label[i];
		}
		
		private static void WriteToSpan(Span<char> span, TimeData timeData)
		{
			Write(span, in timeData);
		}
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int CountDigits(ulong value)
		{
			var digits = 1;
			while (value >= 10UL)
			{
				value /= 10UL;
				digits++;
			}
			return digits;
		}
		
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static void ThrowNegativeTicks(long ticks)
		{
			throw new ArgumentOutOfRangeException(nameof(ticks), ticks, "Ticks must be non-negative.");
		}
		
		// Everything needed to write the result, computed once and shared by both public methods.
		private readonly struct TimeData
		{
			public readonly ulong Whole;
			public readonly uint Frac;
			public readonly int LabelIndex;
			public readonly bool HasFraction;
			public readonly int Digits;
			public readonly int Length;
 
			public TimeData(ulong whole, uint frac, int labelIndex, bool hasFraction)
			{
				Whole = whole;
				Frac = frac;
				LabelIndex = labelIndex;
				HasFraction = hasFraction;
				Digits = CountDigits(whole);
				Length = Digits + (hasFraction ? 3 : 0) + 1 + TimeLabels[labelIndex].Length;
			}
		}
	}
}