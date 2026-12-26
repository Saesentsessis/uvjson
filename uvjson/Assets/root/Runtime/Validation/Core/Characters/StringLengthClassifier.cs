using System.Runtime.CompilerServices;
using Unity.Burst.Intrinsics;

namespace Saesentsessis.Json.Schema.Validation.Core.Characters
{
	/// <summary>
	/// The <see cref="JsonLengthMasks"/> of the <see cref="WindowUnits"/> units at a pointer, for
	/// <see cref="JsonStringLength{TUnits}"/>. AVX2, SSE2 or NEON; callers check that one of them
	/// is supported first. The per-instruction-set methods return false where their instructions are unavailable; the tests call each
	/// one directly.
	/// </summary>
	/// <remarks>
	/// Bytes as signed numbers: continuations (0x80-0xBF) are the ones below 0xC0. Subtracting 0x70 with saturation
	/// leaves the top bit set for 0xF0 and up only.
	/// </remarks>
	internal static unsafe class StringLengthClassifier
	{
		/// <summary>Units the masks cover; all of them must be readable.</summary>
		public const int WindowUnits = 32;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void Utf8(byte* units, out JsonLengthMasks masks)
		{
			if (X86.Avx2.IsAvx2Supported)
				Utf8Avx2(units, out masks);
			else if (Arm.Neon.IsNeonSupported)
				Utf8Neon(units, out masks);
			else
				Utf8Sse2(units, out masks);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void Utf16(ushort* units, bool inCodePoints, out JsonLengthMasks masks)
		{
			if (X86.Avx2.IsAvx2Supported)
				Utf16Avx2(units, inCodePoints, out masks);
			else if (Arm.Neon.IsNeonSupported)
				Utf16Neon(units, inCodePoints, out masks);
			else
				Utf16Sse2(units, inCodePoints, out masks);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool Utf8Avx2(byte* units, out JsonLengthMasks masks)
		{
			if (X86.Avx2.IsAvx2Supported)
			{
				var bytes = X86.Avx.mm256_loadu_si256(units);

				masks.Backslash = Avx2Mask(X86.Avx2.mm256_cmpeq_epi8(bytes, X86.Avx.mm256_set1_epi8((byte)'\\')));
				masks.LetterU = Avx2Mask(X86.Avx2.mm256_cmpeq_epi8(bytes, X86.Avx.mm256_set1_epi8((byte)'u')));
				masks.Uncounted = Avx2Mask(X86.Avx2.mm256_cmpgt_epi8(X86.Avx.mm256_set1_epi8(0xC0), bytes));
				masks.Supplementary = Avx2Mask(X86.Avx2.mm256_subs_epu8(bytes, X86.Avx.mm256_set1_epi8(0x70)));
				return true;
			}

			masks = default;
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool Utf8Sse2(byte* units, out JsonLengthMasks masks)
		{
			if (X86.Sse2.IsSse2Supported)
			{
				var low = X86.Sse2.loadu_si128(units);
				var high = X86.Sse2.loadu_si128(units + 16);

				var backslash = X86.Sse2.set1_epi8((sbyte)'\\');
				masks.Backslash = Sse2Mask(X86.Sse2.cmpeq_epi8(low, backslash), X86.Sse2.cmpeq_epi8(high, backslash));

				var letterU = X86.Sse2.set1_epi8((sbyte)'u');
				masks.LetterU = Sse2Mask(X86.Sse2.cmpeq_epi8(low, letterU), X86.Sse2.cmpeq_epi8(high, letterU));

				var firstLead = X86.Sse2.set1_epi8(-64);
				masks.Uncounted = Sse2Mask(X86.Sse2.cmpgt_epi8(firstLead, low), X86.Sse2.cmpgt_epi8(firstLead, high));

				var offset = X86.Sse2.set1_epi8(0x70);
				masks.Supplementary = Sse2Mask(X86.Sse2.subs_epu8(low, offset), X86.Sse2.subs_epu8(high, offset));
				return true;
			}

			masks = default;
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool Utf16Avx2(ushort* units, bool inCodePoints, out JsonLengthMasks masks)
		{
			if (X86.Avx2.IsAvx2Supported)
			{
				var low = X86.Avx.mm256_loadu_si256(units);
				var high = X86.Avx.mm256_loadu_si256(units + 16);

				// Above 0xFF the narrowing gives 0xFF or 0x00: neither is '\\' or 'u'
				var bytes = Avx2InOrder(X86.Avx2.mm256_packus_epi16(low, high));

				masks.Backslash = Avx2Mask(X86.Avx2.mm256_cmpeq_epi8(bytes, X86.Avx.mm256_set1_epi8((byte)'\\')));
				masks.LetterU = Avx2Mask(X86.Avx2.mm256_cmpeq_epi8(bytes, X86.Avx.mm256_set1_epi8((byte)'u')));
				masks.Uncounted = 0;
				masks.Supplementary = 0;

				if (inCodePoints)
				{
					// 0xDC00 to 0xDFFF: the top six bits are 110111
					var tag = X86.Avx.mm256_set1_epi16(0x37);
					masks.Uncounted = Avx2Mask(Avx2InOrder(X86.Avx2.mm256_packs_epi16(
						X86.Avx2.mm256_cmpeq_epi16(X86.Avx2.mm256_srli_epi16(low, 10), tag),
						X86.Avx2.mm256_cmpeq_epi16(X86.Avx2.mm256_srli_epi16(high, 10), tag))));
				}

				return true;
			}

			masks = default;
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool Utf16Sse2(ushort* units, bool inCodePoints, out JsonLengthMasks masks)
		{
			if (X86.Sse2.IsSse2Supported)
			{
				var units0 = X86.Sse2.loadu_si128(units);
				var units1 = X86.Sse2.loadu_si128(units + 8);
				var units2 = X86.Sse2.loadu_si128(units + 16);
				var units3 = X86.Sse2.loadu_si128(units + 24);

				// Above 0xFF the narrowing gives 0xFF or 0x00: neither is '\\' or 'u'
				var low = X86.Sse2.packus_epi16(units0, units1);
				var high = X86.Sse2.packus_epi16(units2, units3);

				var backslash = X86.Sse2.set1_epi8((sbyte)'\\');
				masks.Backslash = Sse2Mask(X86.Sse2.cmpeq_epi8(low, backslash), X86.Sse2.cmpeq_epi8(high, backslash));

				var letterU = X86.Sse2.set1_epi8((sbyte)'u');
				masks.LetterU = Sse2Mask(X86.Sse2.cmpeq_epi8(low, letterU), X86.Sse2.cmpeq_epi8(high, letterU));
				masks.Uncounted = 0;
				masks.Supplementary = 0;

				if (inCodePoints)
					masks.Uncounted = Sse2Mask(
						X86.Sse2.packs_epi16(Sse2IsLowSurrogate(units0), Sse2IsLowSurrogate(units1)),
						X86.Sse2.packs_epi16(Sse2IsLowSurrogate(units2), Sse2IsLowSurrogate(units3)));

				return true;
			}

			masks = default;
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool Utf8Neon(byte* units, out JsonLengthMasks masks)
		{
			if (Arm.Neon.IsNeonSupported)
			{
				var low = Arm.Neon.vld1q_u8(units);
				var high = Arm.Neon.vld1q_u8(units + 16);

				NeonEscapes(low, high, out masks.Backslash, out masks.LetterU);

				// Two masks for the price of one: 32 lanes each
				var firstLead = Arm.Neon.vdupq_n_s8(-64);
				var firstOfFour = Arm.Neon.vdupq_n_u8(0xF0);
				var both = NeonMasks.Of(Arm.Neon.vcgtq_s8(firstLead, low), Arm.Neon.vcgtq_s8(firstLead, high),
					Arm.Neon.vcgeq_u8(low, firstOfFour), Arm.Neon.vcgeq_u8(high, firstOfFour));

				masks.Uncounted = (uint)both;
				masks.Supplementary = (uint)(both >> 32);
				return true;
			}

			masks = default;
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool Utf16Neon(ushort* units, bool inCodePoints, out JsonLengthMasks masks)
		{
			if (Arm.Neon.IsNeonSupported)
			{
				var bytes = (byte*)units;
				var units0 = Arm.Neon.vld1q_u8(bytes);
				var units1 = Arm.Neon.vld1q_u8(bytes + 16);
				var units2 = Arm.Neon.vld1q_u8(bytes + 32);
				var units3 = Arm.Neon.vld1q_u8(bytes + 48);

				NeonEscapes(NeonMasks.Narrow(units0, units1), NeonMasks.Narrow(units2, units3), out masks.Backslash,
					out masks.LetterU);

				masks.Uncounted = inCodePoints
					? NeonMasks.Of(NeonMasks.HaveTopBits(units0, units1, 0x37), NeonMasks.HaveTopBits(units2, units3, 0x37))
					: 0;
				masks.Supplementary = 0;
				return true;
			}

			masks = default;
			return false;
		}

		// Every helper repeats its instruction-set guard (BC1200, see Utf8CharacterClassifier)

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static uint Avx2Mask(v256 lanes) =>
			X86.Avx2.IsAvx2Supported ? (uint)X86.Avx2.mm256_movemask_epi8(lanes) : 0;

		// Packs work per 128-bit lane (low 0-7, high 0-7, low 8-15, high 8-15)
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v256 Avx2InOrder(v256 packed) =>
			X86.Avx2.IsAvx2Supported ? X86.Avx2.mm256_permute4x64_epi64(packed, 0xD8) : default;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static uint Sse2Mask(v128 low, v128 high) =>
			X86.Sse2.IsSse2Supported
				? (uint)X86.Sse2.movemask_epi8(low) | ((uint)X86.Sse2.movemask_epi8(high) << 16)
				: 0;

		// 0xDC00 to 0xDFFF: the top six bits are 110111
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 Sse2IsLowSurrogate(v128 units) =>
			X86.Sse2.IsSse2Supported
				? X86.Sse2.cmpeq_epi16(X86.Sse2.srli_epi16(units, 10), X86.Sse2.set1_epi16(0x37))
				: default;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static void NeonEscapes(v128 low, v128 high, out uint backslash, out uint letterU)
		{
			if (Arm.Neon.IsNeonSupported)
			{
				var backslashes = Arm.Neon.vdupq_n_u8((byte)'\\');
				var letters = Arm.Neon.vdupq_n_u8((byte)'u');
				var both = NeonMasks.Of(Arm.Neon.vceqq_u8(low, backslashes), Arm.Neon.vceqq_u8(high, backslashes),
					Arm.Neon.vceqq_u8(low, letters), Arm.Neon.vceqq_u8(high, letters));

				backslash = (uint)both;
				letterU = (uint)(both >> 32);
				return;
			}

			backslash = 0;
			letterU = 0;
		}
	}
}
