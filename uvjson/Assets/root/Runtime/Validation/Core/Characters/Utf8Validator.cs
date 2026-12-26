using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Utils;
using Unity.Burst.Intrinsics;

namespace Saesentsessis.Json.Schema.Validation.Core.Characters
{
	/// <summary>
	/// Stage 1's UTF-8 check: a mask of the bytes of a 64-byte block where an ill-formed sequence is detected, by the
	/// lookup algorithm of Keiser and Lemire ("Validating UTF-8 In Less Than One Instruction Per Byte", 2021; as in
	/// simdjson): three nibble table lookups classify every pair of adjacent bytes, and a saturating subtraction marks
	/// where the third and fourth bytes of a sequence must be continuations.
	/// </summary>
	/// <remarks>
	/// <para>An error is detected at or before the first byte that can't continue the sequence: inside a string, that
	/// is at the latest its closing quote, so the error lies before the string's next structural and flags it for the
	/// scalar scan, which reports the exact position. A sequence cut by the end of input isn't flagged: a string cut
	/// there goes through the scalar scan anyway.</para>
	/// <para>AVX2, SSSE3 (so SSE4 players too) and NEON run the lookups. Elsewhere every byte of 0x80 and up is returned, so
	/// every non-ASCII string takes the scalar scan: correct, not tuned.</para>
	/// </remarks>
	internal static unsafe class Utf8Validator
	{
		// Error classes (bit flags) of the lookup tables
		private const byte TooShort = 1 << 0;
		private const byte TooLong = 1 << 1;
		private const byte Overlong3 = 1 << 2;
		private const byte TooLarge = 1 << 3;
		private const byte Surrogate = 1 << 4;
		private const byte Overlong2 = 1 << 5;
		private const byte TooLarge1000 = 1 << 6;
		private const byte Overlong4 = 1 << 6;
		private const byte TwoConts = 1 << 7;
		private const byte Carry = TooShort | TooLong | TwoConts;

		/// <param name="nonAscii">The block's bytes of 0x80 and up (<see cref="JsonCharacterMasks.Unicode"/>).</param>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static ulong Errors(byte* block, ulong nonAscii, ref JsonUnicodeState state)
		{
			// An ASCII block after a block that ended in ASCII: nothing to check, and nothing to carry. Previous may stay:
			// its last three bytes are ASCII, and which ASCII bytes they are makes no difference
			if (nonAscii == 0 && state.PreviousNonAscii == false)
				return 0;

			state.PreviousNonAscii = (nonAscii >> 61) != 0;

			if (X86.Avx2.IsAvx2Supported)
				return ErrorsAvx2(block, ref state);

			if (X86.Ssse3.IsSsse3Supported)
				return ErrorsSsse3(block, ref state);

			if (Arm.Neon.IsNeonSupported)
				return ErrorsNeon(block, ref state);

			return nonAscii;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static ulong ErrorsAvx2(byte* block, ref JsonUnicodeState state)
		{
			if (X86.Avx2.IsAvx2Supported)
			{
				var low = MemoryUtils.Load256(block);
				var high = MemoryUtils.Load256(block + 32);

				var errorsLow = Avx2Check(low, state.Previous);
				var errorsHigh = Avx2Check(high, low);
				state.Previous = high;

				// Valid text is the common case: one test, and the positions only when something is wrong
				var any = X86.Avx2.mm256_or_si256(errorsLow, errorsHigh);

				if (X86.Avx.mm256_testz_si256(any, any) != 0)
					return 0;

				return Avx2NonZero(errorsLow) | ((ulong)Avx2NonZero(errorsHigh) << 32);
			}

			return 0;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static ulong ErrorsSsse3(byte* block, ref JsonUnicodeState state)
		{
			if (X86.Ssse3.IsSsse3Supported)
			{
				var b0 = MemoryUtils.Load128(block);
				var b1 = MemoryUtils.Load128(block + 16);
				var b2 = MemoryUtils.Load128(block + 32);
				var b3 = MemoryUtils.Load128(block + 48);

				var e0 = Ssse3Check(b0, state.Previous.Hi128);
				var e1 = Ssse3Check(b1, b0);
				var e2 = Ssse3Check(b2, b1);
				var e3 = Ssse3Check(b3, b2);
				state.Previous.Hi128 = b3;

				return Ssse3NonZero(e0) | ((ulong)Ssse3NonZero(e1) << 16) | ((ulong)Ssse3NonZero(e2) << 32) |
				       ((ulong)Ssse3NonZero(e3) << 48);
			}

			return 0;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static ulong ErrorsNeon(byte* block, ref JsonUnicodeState state)
		{
			if (Arm.Neon.IsNeonSupported)
			{
				var b0 = Arm.Neon.vld1q_u8(block);
				var b1 = Arm.Neon.vld1q_u8(block + 16);
				var b2 = Arm.Neon.vld1q_u8(block + 32);
				var b3 = Arm.Neon.vld1q_u8(block + 48);

				var e0 = NeonCheck(b0, state.Previous.Hi128);
				var e1 = NeonCheck(b1, b0);
				var e2 = NeonCheck(b2, b1);
				var e3 = NeonCheck(b3, b2);
				state.Previous.Hi128 = b3;

				// Valid text is the common case: one test, and the positions only when something is wrong
				if (Arm.Neon.vmaxvq_u8(Arm.Neon.vorrq_u8(Arm.Neon.vorrq_u8(e0, e1), Arm.Neon.vorrq_u8(e2, e3))) == 0)
					return 0;

				return NeonMasks.Of(Arm.Neon.vtstq_u8(e0, e0), Arm.Neon.vtstq_u8(e1, e1), Arm.Neon.vtstq_u8(e2, e2),
					Arm.Neon.vtstq_u8(e3, e3));
			}

			return 0;
		}

		/// <summary>
		/// Burst 1.8's alignr takes the low half as its first operand, Burst 2.0's as its second, like Intel's
		/// _mm_alignr_epi8. Asked of the instruction itself, with constants only, so the compiler folds it away.
		/// </summary>
		private static bool AlignrTakesLowHalfFirst
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get
			{
				if (X86.Ssse3.IsSsse3Supported)
					return X86.Ssse3.alignr_epi8(X86.Sse2.setzero_si128(), X86.Sse2.set1_epi8(1), 8).ULong0 == 0;

				return false;
			}
		}

		#region AVX2

		// Every helper repeats its instruction-set guard (BC1200, see Utf8CharacterClassifier)

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v256 Avx2Check(v256 input, v256 previous)
		{
			if (X86.Avx2.IsAvx2Supported == false)
				return default;

			// The bytes 1, 2 and 3 positions back, across the 128-bit lanes and from the previous vector
			var shifted = X86.Avx2.mm256_permute2x128_si256(previous, input, 0x21);
			var first = AlignrTakesLowHalfFirst ? shifted : input;
			var second = AlignrTakesLowHalfFirst ? input : shifted;
			var prev1 = X86.Avx2.mm256_alignr_epi8(first, second, 15);
			var prev2 = X86.Avx2.mm256_alignr_epi8(first, second, 14);
			var prev3 = X86.Avx2.mm256_alignr_epi8(first, second, 13);

			var nibble = X86.Avx.mm256_set1_epi8(0x0F);
			var byte1High = X86.Avx2.mm256_shuffle_epi8(Avx2Table(Byte1HighTable),
				X86.Avx2.mm256_and_si256(X86.Avx2.mm256_srli_epi16(prev1, 4), nibble));
			var byte1Low = X86.Avx2.mm256_shuffle_epi8(Avx2Table(Byte1LowTable), X86.Avx2.mm256_and_si256(prev1, nibble));
			var byte2High = X86.Avx2.mm256_shuffle_epi8(Avx2Table(Byte2HighTable),
				X86.Avx2.mm256_and_si256(X86.Avx2.mm256_srli_epi16(input, 4), nibble));

			var special = X86.Avx2.mm256_and_si256(X86.Avx2.mm256_and_si256(byte1High, byte1Low), byte2High);

			// Only 111_____ two back and 1111____ three back reach 0x80: the byte here must be a continuation
			var third = X86.Avx2.mm256_subs_epu8(prev2, X86.Avx.mm256_set1_epi8(0xE0 - 0x80));
			var fourth = X86.Avx2.mm256_subs_epu8(prev3, X86.Avx.mm256_set1_epi8(0xF0 - 0x80));
			var must23 = X86.Avx2.mm256_and_si256(X86.Avx2.mm256_or_si256(third, fourth),
				X86.Avx.mm256_set1_epi8(0x80));

			return X86.Avx2.mm256_xor_si256(must23, special);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static uint Avx2NonZero(v256 bytes) =>
			X86.Avx2.IsAvx2Supported
				? ~(uint)X86.Avx2.mm256_movemask_epi8(X86.Avx2.mm256_cmpeq_epi8(bytes, X86.Avx.mm256_setzero_si256()))
				: 0;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v256 Avx2Table(v128 table) => new v256(table, table);

		#endregion

		#region SSSE3

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 Ssse3Check(v128 input, v128 previous)
		{
			if (X86.Ssse3.IsSsse3Supported == false)
				return default;

			var first = AlignrTakesLowHalfFirst ? previous : input;
			var second = AlignrTakesLowHalfFirst ? input : previous;
			var prev1 = X86.Ssse3.alignr_epi8(first, second, 15);
			var prev2 = X86.Ssse3.alignr_epi8(first, second, 14);
			var prev3 = X86.Ssse3.alignr_epi8(first, second, 13);

			var nibble = X86.Sse2.set1_epi8(0x0F);
			var byte1High = X86.Ssse3.shuffle_epi8(Byte1HighTable, X86.Sse2.and_si128(X86.Sse2.srli_epi16(prev1, 4), nibble));
			var byte1Low = X86.Ssse3.shuffle_epi8(Byte1LowTable, X86.Sse2.and_si128(prev1, nibble));
			var byte2High = X86.Ssse3.shuffle_epi8(Byte2HighTable, X86.Sse2.and_si128(X86.Sse2.srli_epi16(input, 4), nibble));

			var special = X86.Sse2.and_si128(X86.Sse2.and_si128(byte1High, byte1Low), byte2High);

			var third = X86.Sse2.subs_epu8(prev2, X86.Sse2.set1_epi8(0xE0 - 0x80));
			var fourth = X86.Sse2.subs_epu8(prev3, X86.Sse2.set1_epi8(0xF0 - 0x80));
			var must23 = X86.Sse2.and_si128(X86.Sse2.or_si128(third, fourth), X86.Sse2.set1_epi8(unchecked((sbyte)0x80)));

			return X86.Sse2.xor_si128(must23, special);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static uint Ssse3NonZero(v128 bytes) =>
			X86.Sse2.IsSse2Supported
				? ~(uint)X86.Sse2.movemask_epi8(X86.Sse2.cmpeq_epi8(bytes, X86.Sse2.setzero_si128())) & 0xFFFF
				: 0;

		#endregion

		#region NEON

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 NeonCheck(v128 input, v128 previous)
		{
			if (Arm.Neon.IsNeonSupported == false)
				return default;

			var prev1 = Arm.Neon.vextq_u8(previous, input, 15);
			var prev2 = Arm.Neon.vextq_u8(previous, input, 14);
			var prev3 = Arm.Neon.vextq_u8(previous, input, 13);

			var byte1High = Arm.Neon.vqtbl1q_u8(Byte1HighTable, Arm.Neon.vshrq_n_u8(prev1, 4));
			var byte1Low = Arm.Neon.vqtbl1q_u8(Byte1LowTable, Arm.Neon.vandq_u8(prev1, Arm.Neon.vdupq_n_u8(0x0F)));
			var byte2High = Arm.Neon.vqtbl1q_u8(Byte2HighTable, Arm.Neon.vshrq_n_u8(input, 4));

			var special = Arm.Neon.vandq_u8(Arm.Neon.vandq_u8(byte1High, byte1Low), byte2High);

			var third = Arm.Neon.vqsubq_u8(prev2, Arm.Neon.vdupq_n_u8(0xE0 - 0x80));
			var fourth = Arm.Neon.vqsubq_u8(prev3, Arm.Neon.vdupq_n_u8(0xF0 - 0x80));
			var must23 = Arm.Neon.vandq_u8(Arm.Neon.vorrq_u8(third, fourth), Arm.Neon.vdupq_n_u8(0x80));

			return Arm.Neon.veorq_u8(must23, special);
		}

		#endregion

		#region Tables

		// Indexed by the high nibble of the byte before: what that byte allows the byte here to be
		private static v128 Byte1HighTable => new v128(
			// 0_______: ASCII
			TooLong, TooLong, TooLong, TooLong, TooLong, TooLong, TooLong, TooLong,
			// 10______: continuation
			TwoConts, TwoConts, TwoConts, TwoConts,
			// 1100____, 1101____: two-byte lead
			TooShort | Overlong2, TooShort,
			// 1110____: three-byte lead
			TooShort | Overlong3 | Surrogate,
			// 1111____: four-byte lead
			TooShort | TooLarge | TooLarge1000 | Overlong4);

		// Indexed by the low nibble of the byte before
		private static v128 Byte1LowTable => new v128(
			Carry | Overlong3 | Overlong2 | Overlong4,
			Carry | Overlong2,
			Carry, Carry,
			Carry | TooLarge,
			Carry | TooLarge | TooLarge1000, Carry | TooLarge | TooLarge1000, Carry | TooLarge | TooLarge1000,
			Carry | TooLarge | TooLarge1000, Carry | TooLarge | TooLarge1000, Carry | TooLarge | TooLarge1000,
			Carry | TooLarge | TooLarge1000, Carry | TooLarge | TooLarge1000,
			Carry | TooLarge | TooLarge1000 | Surrogate,
			Carry | TooLarge | TooLarge1000, Carry | TooLarge | TooLarge1000);

		// Indexed by the high nibble of the byte here
		private static v128 Byte2HighTable => new v128(
			// 0_______: ASCII
			TooShort, TooShort, TooShort, TooShort, TooShort, TooShort, TooShort, TooShort,
			// 1000____
			TooLong | Overlong2 | TwoConts | Overlong3 | TooLarge1000 | Overlong4,
			// 1001____
			TooLong | Overlong2 | TwoConts | Overlong3 | TooLarge,
			// 101_____
			TooLong | Overlong2 | TwoConts | Surrogate | TooLarge,
			TooLong | Overlong2 | TwoConts | Surrogate | TooLarge,
			// 11______: lead
			TooShort, TooShort, TooShort, TooShort);

		#endregion
	}
}
