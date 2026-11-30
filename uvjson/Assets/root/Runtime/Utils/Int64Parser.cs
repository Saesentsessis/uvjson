using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Utils
{
	[BurstCompile]
	public static unsafe partial class Int64Parser
	{
		// 9 999 999 999 999 999 999 < 2^64, so it still fits a ulong accumulator
		public const int MaxDigits = 19;
		
		// SWAR digit detection
		private const ulong ZerosUtf8 = 0x30_30_30_30_30_30_30_30UL;
		private const ulong ZerosUtf16 = 0x0030_0030_0030_0030UL;
		
		private const ulong BiasUtf8 = 0x76_76_76_76_76_76_76_76UL; // 0x0A + 0x76 = 0x80 -> carries into bit 7 for any value >= 10
		private const ulong BiasUtf16 = 0x7FF6_7FF6_7FF6_7FF6UL;

		private const ulong HighBitsUtf8 = 0x80_80_80_80_80_80_80_80UL;
		private const ulong HighBitsUtf16 = 0x8000_8000_8000_8000UL;
		
		// long.MaxValue = "92233720" "36854775" "807", split into big-endian ASCII limbs.
		private const ulong LimitHeadUtf8 = 0x39_32_32_33_33_37_32_30UL; // "92233720"
		private const ulong LimitMidUtf8 = 0x33_36_38_35_34_37_37_35UL;  // "36854775"
		private const ulong LimitTailPositiveUtf8 = 0x38_30_37UL; // "807"
		private const ulong LimitTailNegativeUtf8 = 0x38_30_38UL; // "808"

		private const ulong LimitHead0Utf16 = 0x3900_3200_3200_3300UL; // "9223"
		private const ulong LimitHead1Utf16 = 0x3300_3700_3200_3000UL; // "3720"
		private const ulong LimitMid0Utf16 = 0x3300_3600_3800_3500UL;  // "3685"
		private const ulong LimitMid1Utf16 = 0x3400_3700_3700_3500UL;  // "4775"
		private const ulong LimitTailPositiveUtf16 = 0x3800_3000_3700UL; // "807" (48 bits: three chars)
		private const ulong LimitTailNegativeUtf16 = 0x3800_3000_3800UL; // "808"
		
		private const ulong LowNibblesUtf8 = 0x0F_0F_0F_0F_0F_0F_0F_0FUL;
		private const ulong LowNibblesUtf16 = 0x000F_000F_000F_000FUL;
		
		[BurstCompile(DisableSafetyChecks = true, OptimizeFor = OptimizeFor.Performance)]
		public static bool TryParse(byte* utf8Ptr, int length, out long result)
		{
			result = 0L;
			
			var negative = *utf8Ptr is (byte)'-';

			if (negative)
			{
				utf8Ptr++;
				length--;

				if (length == 0)
					return false;
			}

			if ((uint)(*utf8Ptr - '0') > 9u)
				return false;

			// Pray for the compiler to perform constant folding on negative bool for GetNumberLength
			var digitCount = negative
				? GetNumberLength(utf8Ptr, length, true)
				: GetNumberLength(utf8Ptr, length, false);

			if (digitCount == 0)
				return false;
			
			var magnitude = ParseDigits(utf8Ptr, digitCount);
			result = negative ? unchecked(-magnitude) : magnitude;
			return true;
		}

		[BurstCompile(DisableSafetyChecks = true, OptimizeFor = OptimizeFor.Performance)]
		public static bool TryParse(ushort* utf16Ptr, int length, out long result)
		{
			result = 0L;

			var negative = *utf16Ptr is '-';

			if (negative)
			{
				utf16Ptr++;
				length--;

				if (length == 0)
					return false;
			}

			if ((uint)(*utf16Ptr - '0') > 9u)
				return false;
			
			// Pray for the compiler to perform constant folding on negative bool for GetNumberLength
			var digitCount = negative
				? GetNumberLength(utf16Ptr, length, true)
				: GetNumberLength(utf16Ptr, length, false);

			if (digitCount == 0)
				return false;
			
			var magnitude = ParseDigits(utf16Ptr, digitCount);
			result = negative ? unchecked(-magnitude) : magnitude;
			return true;
		}
		
		/// <summary>
		/// Measures the run of utf8 digits that starts at utf8Ptr[0] and decides whether it is an acceptable number
		/// magnitude. Returns the digit count (1..19) if accepted, or 0 if rejected. Rejected means any of:
		///		- 20 or more sequential digits (overflow)
		///		- starts with '0' and has more digits after it ("00", "01", ...)
		///		- 19 digits and larger than long.MaxValue (or long.MinValue when <paramref name="negative"/> is true.)
		///
		/// Contract (not checked in release):
		///		- length >= 1
		///		- buffer[0] is '0'..'9'
		///		- buffer is readable for [0, length), so nothing outside of it is never touched
		///
		/// On acceptance the magnitude is guaranteed to fit in 63 bits (64 for negative), so pass 2 can
		/// accumulate in a ulong with no checks at all. The caller strips the sign and passes it in as
		/// <paramref name="negative"/>; at call sites it should be a compile-time constant (or the
		/// method gets inlined into two sign-specific copies) so the limit folds away.
		/// 
		/// What else follows the digit run is not judged here.
		/// </summary>
		/// <param name="utf8Ptr">Pointer to a char* buffer.</param>
		/// <param name="length">Size of the <see cref="utf8Ptr"/> buffer.</param>
		/// <param name="negative">Whether we are trying to parse positive or negative number.</param>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int GetNumberLength(byte* utf8Ptr, int length, bool negative)
		{
			Unity.Burst.CompilerServices.Hint.Assume(length > 0);
			
			int digits;

			if (Unity.Burst.CompilerServices.Hint.Likely(length >= 20))
			{
				// Enough bytes to validate number length with at most three 8-byte loads, touching utf8Ptr[0..19] only.
				if (X86.Sse2.IsSse2Supported)
					digits = CountDigits20Sse2(utf8Ptr);
				else
					digits = CountDigits20Swar(utf8Ptr);
			}
			else
			{
				// Reached tail of the stream - can't over-read, so go byte by byte
				// Only reachable in the last 19 bytes of the input
				digits = 1; // utf8Ptr[0] is a digit by contract
				while (digits < length && (uint)(utf8Ptr[digits] - '0') <= 9u)
					digits++;
			}

			var first = *utf8Ptr;
			
			// '0' is only legal as number 0 itself
			var valid = (digits <= MaxDigits) & ((first != (byte)'0') | (digits == 1));
			
			// Only 19-digit numbers starting with '9' can possibly exceed the limit (long.MaxValue, long.MinValue),
			// so everything else skips the compare. Reads utf8Ptr[0..18], which is in bounds because digits == 19
			// implies byte buffer length >= 19.
			if (valid & (digits == MaxDigits) & (first == (byte)'9'))
				valid = ExceedsLimit(utf8Ptr, negative) == false;
			
			return math.select(0, digits, valid);
		}

		/// <summary>
		/// Measures the run of utf16 digits that starts at utf16Ptr[0] and decides whether it is an acceptable number
		/// magnitude. Returns the digit count (1..19) if accepted, or 0 if rejected. Rejected means any of:
		///		- 20 or more sequential digits (overflow)
		///		- starts with '0' and has more digits after it ("00", "01", ...)
		///		- 19 digits and larger than long.MaxValue (or long.MinValue when <paramref name="negative"/> is true.)
		///
		/// Contract:
		///		- length >= 1
		///		- buffer[0] is '0'..'9'
		///		- buffer is readable for [0, length), so nothing outside of it is never touched
		///
		/// On acceptance the magnitude is guaranteed to fit in 63 bits (64 for negative), so pass 2 can
		/// accumulate in a ulong with no checks at all. The caller strips the sign and passes it in as
		/// <paramref name="negative"/>; at call sites it should be a compile-time constant (or the
		/// method gets inlined into two sign-specific copies) so the limit folds away.
		/// 
		/// What else follows the digit run is not judged here.
		/// </summary>
		/// <param name="utf16Ptr">Pointer to a char* buffer.</param>
		/// <param name="length">Size of the <see cref="utf16Ptr"/> buffer.</param>
		/// <param name="negative">Whether we are trying to parse positive or negative number.</param>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int GetNumberLength(ushort* utf16Ptr, int length, bool negative)
		{
			Unity.Burst.CompilerServices.Hint.Assume(length > 0);
			
			int digits;

			if (Unity.Burst.CompilerServices.Hint.Likely(length >= 20))
			{
				// Enough bytes to validate number length with at most five 8-byte loads, touching utf16Ptr[0..19] only.
				if (X86.Avx2.IsAvx2Supported)
					digits = CountDigits20Avx2(utf16Ptr);
				else if (X86.Sse2.IsSse2Supported)
					digits = CountDigits20Sse2(utf16Ptr);
				else
					digits = CountDigits20Swar(utf16Ptr);
			}
			else
			{
				// Reached tail of the stream - can't over-read, so go byte by byte
				// Only reachable in the last 19 bytes of the input
				digits = 1; // utf16Ptr[0] is a digit by contract
				while (digits < length && (uint)(utf16Ptr[digits] - '0') <= 9u)
					digits++;
			}

			var first = utf16Ptr[0];
			
			// '0' is only legal as number 0 itself
			var valid = (digits <= MaxDigits) & ((first != (byte)'0') | (digits == 1));
			
			// Only 19-digit numbers starting with '9' can possibly exceed the limit (long.MaxValue, long.MinValue),
			// so everything else skips the compare. Reads utf16Ptr[0..18], which is in bounds because digits == 19
			// implies byte buffer length >= 19.
			if (valid & (digits == MaxDigits) & (first == (byte)'9'))
				valid = ExceedsLimit(utf16Ptr, negative) == false;
			
			return math.select(0, digits, valid);
		}
		
		/// <summary>
		/// Converts a run of utf8 digits into a 64-bit whole number without any safety checks.
		/// 
		/// Contract:
		///		- length > 0
		///		- utf8Ptr[0..length) is a digit '0'..'9'
		///
		/// Bytes are read strictly inside [0..length) range. 
		/// </summary>
		/// <param name="utf8Ptr">Pointer to a byte* buffer.</param>
		/// <param name="length">Amount of symbols the digit run spans.</param>
		/// <returns>Unsigned, 64-bit whole number.</returns>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static long ParseDigits(byte* utf8Ptr, int length)
		{
			ulong result;
 
			if (length <= 8)
			{
				result = Parse8DigitsUtf8(LoadDigitsRightAligned(utf8Ptr, length));
			}
			else if (length <= 16)
			{
				// first (length - 8) digits + last 8 digits. The last 8 are read as one overlapping load that
				// ends exactly at the end of the number, so nothing outside the range is touched.
				var head = Parse8DigitsUtf8(LoadDigitsRightAligned(utf8Ptr, length - 8));
				var tail = Parse8DigitsUtf8(MemoryUtils.Load64(utf8Ptr + length - 8) & LowNibblesUtf8);
				result = head * 100_000_000UL + tail;
			}
			else
			{
				// 17..19 digits: 1..3 leading digits, then two full blocks of 8. The three conversions are
				// independent of each other, so their multiply chains overlap in the pipeline.
				var head = Parse8DigitsUtf8(LoadDigitsRightAligned(utf8Ptr, length - 16));
				var mid = Parse8DigitsUtf8(MemoryUtils.Load64(utf8Ptr + length - 16) & LowNibblesUtf8);
				var tail = Parse8DigitsUtf8(MemoryUtils.Load64(utf8Ptr + length - 8) & LowNibblesUtf8);
				result = head * 10_000_000_000_000_000UL + mid * 100_000_000UL + tail;
			}
 
			return (long)result;
		}
		
		/// <summary>
		/// Converts a run of utf16 digits into a 64-bit whole number without any safety checks.
		/// 
		/// Contract:
		///		- length > 0
		///		- utf16Ptr[0..length) is a digit '0'..'9'
		///
		/// Bytes are read strictly inside [0..length) range. 
		/// </summary>
		/// <param name="utf16Ptr">Pointer to a ushort* buffer.</param>
		/// <param name="length">Amount of symbols the digit run spans.</param>
		/// <returns>Unsigned, 64-bit whole number.</returns>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static long ParseDigits(ushort* utf16Ptr, int length)
		{
			ulong result;
 
			if (length < 4)
			{
				// 1..3 chars: two overlapping 4-byte loads ([0,2) and [length-2,length)), or a single char.
				ulong x;
				if (length >= 2)
					x = MemoryUtils.Load32(utf16Ptr) | ((ulong)MemoryUtils.Load32(utf16Ptr + length - 2) << ((length - 2) * 16));
				else
					x = utf16Ptr[0];
 
				// Push the chars to the top lanes (zeros come in below) and keep each lane's low nibble.
				result = Parse4DigitsUtf16((x << ((4 - length) * 16)) & LowNibblesUtf16);
			}
			else
			{
				// Split into a head of 1..4 digits and `blocks` full 4-digit blocks aligned to the end of the number.
				// length: 4 -> 0 blocks | 5..8 -> 1 | 9..12 -> 2 | 13..16 -> 3 | 17..19 -> 4
				var blocks = (length - 1) >> 2;
				var headDigits = length - blocks * 4;
 
				// Head: the first word already holds the head digits in its lowest lanes; shifting left by the
				// number of surplus lanes right-aligns them and drops the rest.
				result = Parse4DigitsUtf16((MemoryUtils.Load64(utf16Ptr) << ((4 - headDigits) * 16)) & LowNibblesUtf16);
 
				// Blocks from most to least significant. Each one is an exact, in-bounds 4-char load.
				if (blocks >= 4) result = result * 10_000UL + Parse4DigitsUtf16(MemoryUtils.Load64(utf16Ptr + length - 16) & LowNibblesUtf16);
				if (blocks >= 3) result = result * 10_000UL + Parse4DigitsUtf16(MemoryUtils.Load64(utf16Ptr + length - 12) & LowNibblesUtf16);
				if (blocks >= 2) result = result * 10_000UL + Parse4DigitsUtf16(MemoryUtils.Load64(utf16Ptr + length - 8) & LowNibblesUtf16);
				if (blocks >= 1) result = result * 10_000UL + Parse4DigitsUtf16(MemoryUtils.Load64(utf16Ptr + length - 4) & LowNibblesUtf16);
			}
 
			return (long)result;
		}

		#region Count Digits
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int CountDigits20Swar(byte* ptr)
		{
			var m = NonDigitMaskUtf8(MemoryUtils.Load64(ptr));

			if (m != 0)
				return math.tzcnt(m) >> 3;
				
			m = NonDigitMaskUtf8(MemoryUtils.Load64(ptr + 8));

			if (m != 0)
				return 8 + (math.tzcnt(m) >> 3);

			m = NonDigitMaskUtf8(MemoryUtils.Load64(ptr + 12));
			return 12 + (math.tzcnt(m) >> 3);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int CountDigits20Swar(ushort* ptr)
		{
			var m = NonDigitMaskUtf16(MemoryUtils.Load64(ptr)); // chars 0..3
			
			if (Unity.Burst.CompilerServices.Hint.Likely(m != 0))
				return math.tzcnt(m) >> 4;
 
			m = NonDigitMaskUtf16(MemoryUtils.Load64(ptr + 4)); // chars 4..7
			
			if (Unity.Burst.CompilerServices.Hint.Unlikely(m != 0))
				return 4 + (math.tzcnt(m) >> 4);
 
			m = NonDigitMaskUtf16(MemoryUtils.Load64(ptr + 8)); // chars 8..11
			
			if (Unity.Burst.CompilerServices.Hint.Unlikely(m != 0))
				return 8 + (math.tzcnt(m) >> 4);
 
			m = NonDigitMaskUtf16(MemoryUtils.Load64(ptr + 12)); // chars 12..15
			
			if (Unity.Burst.CompilerServices.Hint.Likely(m != 0))
				return 12 + (math.tzcnt(m) >> 4);
 
			// Chars 16..19 exist because length >= 20. No non-digit -> tzcnt(0) = 64 -> 16 + 4 = 20.
			m = NonDigitMaskUtf16(MemoryUtils.Load64(ptr + 16));
			return 16 + (math.tzcnt(m) >> 4);
		}

		// Guarded itself (BC1200 on targets without AVX2 otherwise: Burst checks a helper before inlining it)
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int CountDigits20Avx2(ushort* ptr)
		{
			if (X86.Avx2.IsAvx2Supported)
			{
				var add = X86.Avx.mm256_set1_epi16(0x7FD0);
				var limit = X86.Avx.mm256_set1_epi16(-32758); // 0x800A
 
				var chars0 = X86.Avx.mm256_loadu_si256(ptr);      // chars 0..15
				var chars1 = X86.Avx.mm256_loadu_si256(ptr + 4);  // chars 4..19
 
				// movemask_epi8 yields two bits per 16-bit lane: bit pair i <=> char i of the loaded window is a digit
				var digits0 = (uint)X86.Avx2.mm256_movemask_epi8(X86.Avx2.mm256_cmpgt_epi16(limit, X86.Avx2.mm256_add_epi16(chars0, add)));
				var digits1 = (uint)X86.Avx2.mm256_movemask_epi8(X86.Avx2.mm256_cmpgt_epi16(limit, X86.Avx2.mm256_add_epi16(chars1, add)));
 
				// Chars 16..19 are lanes 12..15 of the second window = bits 24..31. Stitch them on top of chars 0..15 (bits 0..31).
				var digitBits = digits0 | ((ulong)(digits1 >> 24) << 32);
 
				// First zero bit = first non-digit; two bits per char. Bits above 39 of ~digitBits are ones, so capped at 20.
				return math.tzcnt(~digitBits) >> 1;
			}

			return CountDigits20Swar(ptr);
		}

		// Guarded itself (BC1200 on targets without SSE2, such as ARM, otherwise: Burst checks a helper before inlining it)
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int CountDigits20Sse2(byte* ptr)
		{
			if (X86.Sse2.IsSse2Supported)
			{
				var add = X86.Sse2.set1_epi8(0x50);
				var limit = X86.Sse2.set1_epi8(-118); // 0x8A

				var chars0 = X86.Sse2.loadu_si128(ptr);      // chars 0..15
				var chars1 = X86.Sse2.loadu_si128(ptr + 4);  // chars 4..19

				// movemask_epi8 yields one bit per byte: bit i <=> char i of the loaded window is a digit
				var digits0 = X86.Sse2.movemask_epi8(X86.Sse2.cmpgt_epi8(limit, X86.Sse2.add_epi8(chars0, add)));
				var digits1 = X86.Sse2.movemask_epi8(X86.Sse2.cmpgt_epi8(limit, X86.Sse2.add_epi8(chars1, add)));

				// Chars 16..19 are lanes 12..15 of the second window = bits 12..15. Stitch them on top of chars 0..15 (bits 0..15).
				var digitBits = digits0 | ((digits1 >> 12) << 16);

				// First zero bit = first non-digit; one bit per char. Bits above 19 of ~digitBits are ones, so capped at 20.
				return math.tzcnt(~digitBits);
			}

			return CountDigits20Swar(ptr);
		}

		// Guarded itself (BC1200 on targets without SSE2, such as ARM, otherwise: Burst checks a helper before inlining it)
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int CountDigits20Sse2(ushort* ptr)
		{
			if (X86.Sse2.IsSse2Supported)
			{
				var add = X86.Sse2.set1_epi8(0x50);
				var limit = X86.Sse2.set1_epi8(-118); // 0x8A
	
				var chars0 = X86.Sse2.loadu_si128(ptr);       // chars 0..7
				var chars1 = X86.Sse2.loadu_si128(ptr + 8);   // chars 8..15
				var chars2 = X86.Sse2.loadu_si128(ptr + 12);  // chars 12..19
	
				var bytes01 = X86.Sse2.packus_epi16(chars0, chars1); // chars 0..15
				var bytes2 = X86.Sse2.packus_epi16(chars2, chars2);  // chars 12..19, repeated in the upper half
	
				// bit i set <=> byte i is a digit
				var digits01 = X86.Sse2.movemask_epi8(X86.Sse2.cmpgt_epi8(limit, X86.Sse2.add_epi8(bytes01, add)));
				var digits2 = X86.Sse2.movemask_epi8(X86.Sse2.cmpgt_epi8(limit, X86.Sse2.add_epi8(bytes2, add)));
	
				// Chars 16..19 are bits 4..7 of the last mask. Stitch them on top of chars 0..15.
				var digitBits = digits01 | (((digits2 >> 4) & 0xF) << 16);
 
				// First zero bit = first non-digit. Bits above 19 of ~digitBits are all ones, so the result is capped at 20.
				return math.tzcnt(~digitBits);
			}

			return CountDigits20Swar(ptr);
		}

		#endregion

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool ExceedsLimit(byte* ptr, bool negative)
		{
			var head = MemoryUtils.ReverseEndianness(MemoryUtils.Load64(ptr)); // digits 0..7
			var mid = MemoryUtils.ReverseEndianness(MemoryUtils.Load64(ptr + 8)); // digits 8..15
			var tail = MemoryUtils.ReverseEndianness(MemoryUtils.Load64(ptr + 11)) & 0xFF_FFFFUL; // bytes 11..18, low 24 bits = digits 16..18

			var limitTail = math.select(LimitTailPositiveUtf8, LimitTailNegativeUtf8, negative);

			return (head > LimitHeadUtf8) | ((head == LimitHeadUtf8) & ((mid > LimitMidUtf8) | ((mid == LimitMidUtf8) & (tail > limitTail))));
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool ExceedsLimit(ushort* ptr, bool negative)
		{
			var head0 = MemoryUtils.ReverseEndianness(MemoryUtils.Load64(ptr)); // digits 0..3
			var head1 = MemoryUtils.ReverseEndianness(MemoryUtils.Load64(ptr + 4)); // digits 4..7
			var mid0 = MemoryUtils.ReverseEndianness(MemoryUtils.Load64(ptr + 8)); // digits 8..11
			var mid1 = MemoryUtils.ReverseEndianness(MemoryUtils.Load64(ptr + 12)); // digits 12..15
			var tail = MemoryUtils.ReverseEndianness(MemoryUtils.Load64(ptr + 15)) & 0xFFFF_FFFF_FFFFUL; // bytes 30..38, low 48 bits = digits 16..18

			var limitTail = math.select(LimitTailPositiveUtf16, LimitTailNegativeUtf16, negative);

			var eq0 = head0 == LimitHead0Utf16;
			var eq1 = eq0 & (head1 == LimitHead1Utf16);
			var eq2 = eq1 & (mid0 == LimitMid0Utf16);
			var eq3 = eq2 & (mid1 == LimitMid1Utf16);

			return (head0 > LimitHead0Utf16)
			       | (eq0 & (head1 > LimitHead1Utf16))
			       | (eq1 & (mid0 > LimitMid0Utf16))
			       | (eq2 & (mid1 > LimitMid1Utf16))
			       | (eq3 & (tail > limitTail));
		}

		// Bit 7 of byte is set if byte is not '0'..'9'.
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong NonDigitMaskUtf8(ulong word)
		{
			// digits -> 0..9, everything else -> 10..255
			var x = word ^ ZerosUtf8;

			// (x + 0x76) catches 10..127 (0x7F), (| x) catches 128..255 (0x80..0xFF)
			return ((x + BiasUtf8) | x) & HighBitsUtf8;
		}

		// Bit 15 of char is set if char is not '0'..'9'.
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong NonDigitMaskUtf16(ulong word)
		{
			// digits -> 0..9, everything else -> 10..65535
			var x = word ^ ZerosUtf16;

			// (x + 0x7FF6) catches 10..32767 (0x7FFF), (| x) catches 32768..65535 (0x8000..0xFFFF)
			return ((x + BiasUtf16) | x) & HighBitsUtf16;
		}
		
		/// <summary>
		/// Loads n (1..8) digits without reading past them and returns them as eight bytes holding the digit
		/// values 0..9, right-aligned: the last digit sits in byte 7 and the missing leading positions are
		/// zero. Leading zeros don't change a number, so a short input needs no special handling afterwards.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong LoadDigitsRightAligned(byte* p, int n)
		{
			ulong x; // the n digits in bytes 0..n-1, everything above is zero
 
			if (n == 8)
			{
				x = MemoryUtils.Load64(p);
			}
			else if (n >= 4)
			{
				// two overlapping 4-byte loads: [0,4) and [n-4,n). The overlap holds identical bytes, so OR is fine.
				x = MemoryUtils.Load32(p) | ((ulong)MemoryUtils.Load32(p + n - 4) << ((n - 4) * 8));
			}
			else if (n >= 2)
			{
				x = MemoryUtils.Load16(p) | ((ulong)MemoryUtils.Load16(p + n - 2) << ((n - 2) * 8));
			}
			else
			{
				x = *p;
			}
 
			// Push the digits to the top bytes (the zero bytes shift in at the bottom), and keep only the low
			// nibble of each byte: for '0'..'9' that is the digit value, so no subtraction of '0' is needed.
			return (x << ((8 - n) * 8)) & LowNibblesUtf8;
		}
		
		/// <summary>
		/// SWAR conversion of eight digit values (0..9 per byte, first digit in the lowest byte) into a number
		/// 0..99_999_999: merge neighboring digits into pairs, then pairs into groups of four, then combine
		/// the two groups with a multiply whose upper half carries the result.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong Parse8DigitsUtf8(ulong digits)
		{
			const ulong mask = 0x000000FF000000FFUL;
			const ulong mul1 = 0x000F424000000064UL; // 100 + (1_000_000 << 32)
			const ulong mul2 = 0x0000271000000001UL; // 1 + (10_000 << 32)
 
			digits = digits * 10 + (digits >> 8); // bytes 0, 2, 4, 6 now hold the two-digit pairs (0..99)
			return ((digits & mask) * mul1 + ((digits >> 16) & mask) * mul2) >> 32;
		}
		
		/// <summary>
		/// SWAR conversion of four digit values (0..9 per 16-bit lane, first digit in the lowest lane) into 0..9999:
		/// merge neighbors into pairs, then combine the two pairs with one multiply whose upper half carries the result.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong Parse4DigitsUtf16(ulong digits)
		{
			digits = digits * 10 + (digits >> 16); // lanes 0 and 2 now hold the two-digit pairs (0..99)
			return ((digits & 0x0000_FFFF_0000_FFFFUL) * 0x0000_0064_0000_0001UL) >> 32; // pair0 * 100 + pair2
		}
	}
}