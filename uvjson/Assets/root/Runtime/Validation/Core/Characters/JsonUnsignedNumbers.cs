using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Utils;
using Unity.Burst.Intrinsics;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Validation.Core.Characters
{
	/// <summary>
	/// Reads the digits of whole numbers as a <c>ulong</c>. False if there are too many digits, or a zero with more digits after it. The unit at the
	/// index has to be a digit.
	/// </summary>
	/// <remarks>
	/// Hashes and random ids have 19 or 20 digits, about as often, and the length of others varies too. So the only branches are on more
	/// than 8 (not on x86) and more than 15 or 16 digits.
	/// </remarks>
	internal static unsafe class JsonUnsignedNumbers<TUnits> where TUnits : struct, ICodeUnits
	{
		/// <summary>One more than the longest number has: enough to see that there are too many.</summary>
		public const int WindowUnits = 21;

		private const int MaxDigits = 20;
		private const ulong LowNibbles = 0x0F0F_0F0F_0F0F_0F0Ful;
		private const ulong TenToThe8 = 100_000_000ul;
		private const ulong TenToThe16 = 10_000_000_000_000_000ul;

		/// <summary>At any place.</summary>
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static bool TryRead(byte* data, int length, int index, out int digits, out ulong value)
		{
			if (length - index >= WindowUnits)
				return TryReadWindow(data, index, out digits, out value);

			var units = default(TUnits);
			digits = 1;

			while (index + digits < length && (uint)(units.Load(data, index + digits) - '0') <= 9u)
				digits++;

			if (digits > 16)
				return TryReadLong(data, index, digits, out value);

			value = (ulong)units.ParseDigits(data, index, digits);
			return digits == 1 || units.Load(data, index) != '0';
		}

		/// <summary>With <see cref="WindowUnits"/> units that can be read.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool TryReadWindow(byte* data, int index, out int digits, out ulong value)
		{
			var units = default(TUnits);

			if (X86.Sse4_1.IsSse41Supported)
			{
				var bytes = units.LoadNarrow16(data, index);
				var mask = DigitMask(bytes);

				if (mask == 0xFFFF)
				{
					// Units 5 to 20: the last 5 of them are new
					mask |= (DigitMask(units.LoadNarrow16(data, index + 5)) & 0xF800) << 5;
					digits = math.tzcnt(~mask);
					return TryReadLong(data, index, digits, out value);
				}

				digits = math.tzcnt(~mask);

				// The last digit goes to the last byte. A negative position gives a zero
				var positions = X86.Sse2.add_epi8(X86.Sse2.set1_epi8((sbyte)(digits - 16)),
					new v128(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15));

				value = Parse16Digits(X86.Ssse3.shuffle_epi8(bytes, positions));
				return (bytes.Byte0 != '0') | (digits == 1);
			}

			var first = units.LoadNarrow(data, index);
			var others = Int64Parser.NonDigitMaskUtf8(first);

			if (others != 0)
			{
				digits = math.tzcnt(others) >> 3;
				value = Int64Parser.Parse8Digits((first << ((8 - digits) * 8)) & LowNibbles);
				return ((byte)first != '0') | (digits == 1);
			}

			others = Int64Parser.NonDigitMaskUtf8(units.LoadNarrow(data, index + 8));

			if (others != 0)
			{
				digits = 8 + (math.tzcnt(others) >> 3);

				// In two steps: 8 digits move all of them out, and one shift by 64 would move none
				value = Int64Parser.Parse8Digits(((first << ((15 - digits) * 8)) << 8) & LowNibbles) * TenToThe8 +
				        Int64Parser.Parse8Digits(units.LoadNarrow(data, index + digits - 8) & LowNibbles);
				return (byte)first != '0';
			}

			// 64 without another unit: 21
			digits = 13 + (math.tzcnt(Int64Parser.NonDigitMaskUtf8(units.LoadNarrow(data, index + 13))) >> 3);
			return TryReadLong(data, index, digits, out value);
		}

		/// <summary>16 to 21 digits: up to 4 of them, and 16 more.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool TryReadLong(byte* data, int index, int digits, out ulong value)
		{
			var units = default(TUnits);
			var first = units.LoadNarrow(data, index);

			// The leading digits to the top of 4 bytes, none if there are 16. Pairs of digits, then both pairs
			var head = (uint)((ulong)(uint)first << ((MaxDigits - digits) * 8)) & 0x0F0F_0F0Fu;
			head = (head * 10 + (head >> 8)) & 0x00FF_00FFu;
			head = (head * 0x0064_0001u) >> 16;

			ulong tail;

			if (X86.Sse4_1.IsSse41Supported)
				tail = Parse16Digits(units.LoadNarrow16(data, index + digits - 16));
			else
				tail = Int64Parser.Parse8Digits(units.LoadNarrow(data, index + digits - 16) & LowNibbles) * TenToThe8 +
				       Int64Parser.Parse8Digits(units.LoadNarrow(data, index + digits - 8) & LowNibbles);

			value = head * TenToThe16 + tail;

			// 1844 is the most that fits, and with it the sum can still wrap
			return (digits <= MaxDigits) & (head <= 1844) & (value >= tail) & ((byte)first != '0');
		}

		// Bit i: byte i is a digit. Guarded itself, or Burst fails on targets without the instructions
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int DigitMask(v128 bytes)
		{
			if (X86.Sse2.IsSse2Supported)
				return X86.Sse2.movemask_epi8(X86.Sse2.cmpgt_epi8(X86.Sse2.set1_epi8(-118), X86.Sse2.add_epi8(bytes, X86.Sse2.set1_epi8(0x50))));

			return 0;
		}

		// Of digits, or zeros, the first in the lowest byte: neighbours become pairs, those groups of 4, those groups of 8
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong Parse16Digits(v128 digits)
		{
			if (X86.Sse4_1.IsSse41Supported)
			{
				var pairs = X86.Ssse3.maddubs_epi16(X86.Sse2.and_si128(digits, X86.Sse2.set1_epi8(0x0F)), X86.Sse2.set1_epi16(0x010A));
				var fours = X86.Sse2.madd_epi16(pairs, X86.Sse2.set1_epi32(0x0001_0064));
				var eights = X86.Sse2.madd_epi16(X86.Sse4_1.packus_epi32(fours, fours), X86.Sse2.set1_epi32(0x0001_2710)).ULong0;

				return (uint)eights * TenToThe8 + (eights >> 32);
			}

			return 0;
		}
	}
}
