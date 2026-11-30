using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Utils;
using Unity.Burst.CompilerServices;
using Unity.Burst.Intrinsics;

namespace Saesentsessis.Json.Schema.Validation.Core
{
	/// <summary>
	/// The UTF-16 half of stage 1: the <see cref="JsonCharacterMasks"/> of a 64-unit (128-byte) block. Each
	/// instruction set clamps the units to 0xFF, narrows them to bytes and classifies those bytes with
	/// <see cref="Utf8CharacterClassifier"/>; the surrogate mask comes from the 16-bit units themselves.
	/// </summary>
	/// <remarks>
	/// Clamping keeps every unit up to 0xFF as it is and turns every other unit into 0xFF, which no mask but
	/// <see cref="JsonCharacterMasks.Unicode"/> classifies, so every unit above 0x7F stays a plain token unit and the
	/// control mask stays exact. <see cref="JsonCharacterMasks.Unicode"/> is replaced by the high surrogates
	/// (0xD800-0xDBFF) and <see cref="JsonCharacterMasks.UnicodeTrail"/> holds the low ones (0xDC00-0xDFFF): other
	/// non-ASCII units need no validation. The per-instruction-set methods return false where
	/// their instructions are unavailable; the tests call each one directly.
	/// </remarks>
	internal static unsafe class Utf16CharacterClassifier
	{
		private const int BlockUnits = JsonBlockReader<Utf16CodeUnits>.BlockUnits;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void Classify(byte* block, out JsonCharacterMasks masks)
		{
			if (X86.Avx2.IsAvx2Supported)
				ClassifyAvx2(block, out masks);
			else if (X86.Sse2.IsSse2Supported)
				ClassifySse2(block, out masks);
			else if (Arm.Neon.IsNeonSupported)
				ClassifyNeon(block, out masks);
			else
				ClassifyScalar(block, out masks);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool ClassifyAvx2(byte* block, out JsonCharacterMasks masks)
		{
			if (X86.Avx2.IsAvx2Supported)
			{
				var u0 = MemoryUtils.Load256(block);
				var u1 = MemoryUtils.Load256(block + 32);
				var u2 = MemoryUtils.Load256(block + 64);
				var u3 = MemoryUtils.Load256(block + 96);
				var clamp = X86.Avx.mm256_set1_epi16(0xFF);

				// packus works per 128-bit lane: the result holds the quadwords in the order a0 b0 a1 b1, and the
				// permute (0, 2, 1, 3) restores a0 a1 b0 b1
				var low = X86.Avx2.mm256_permute4x64_epi64(X86.Avx2.mm256_packus_epi16(
					X86.Avx2.mm256_min_epu16(u0, clamp), X86.Avx2.mm256_min_epu16(u1, clamp)), 0xD8);
				var high = X86.Avx2.mm256_permute4x64_epi64(X86.Avx2.mm256_packus_epi16(
					X86.Avx2.mm256_min_epu16(u2, clamp), X86.Avx2.mm256_min_epu16(u3, clamp)), 0xD8);

				Utf8CharacterClassifier.ClassifyAvx2(low, high, out masks);

				// Surrogates: unit & 0xFC00 == 0xD800 (high) or 0xDC00 (low), as 16-bit all-ones lanes packed to
				// bytes the same way
				masks.Unicode = Avx2SurrogateMask(u0, u1, u2, u3, unchecked((short)0xD800));
				masks.UnicodeTrail = Avx2SurrogateMask(u0, u1, u2, u3, unchecked((short)0xDC00));
				return true;
			}

			masks = default;
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool ClassifySse2(byte* block, out JsonCharacterMasks masks)
		{
			if (X86.Sse2.IsSse2Supported)
			{
				var high = 0ul;
				var low = 0ul;

				var b0 = Sse2Narrow(block, ref high, ref low, 0);
				var b1 = Sse2Narrow(block + 32, ref high, ref low, 16);
				var b2 = Sse2Narrow(block + 64, ref high, ref low, 32);
				var b3 = Sse2Narrow(block + 96, ref high, ref low, 48);

				Utf8CharacterClassifier.ClassifySse(b0, b1, b2, b3, out masks);
				masks.Unicode = high;
				masks.UnicodeTrail = low;
				return true;
			}

			masks = default;
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool ClassifyNeon(byte* block, out JsonCharacterMasks masks)
		{
			if (Arm.Neon.IsNeonSupported)
			{
				var b0 = NeonNarrow(block, out var h0, out var l0);
				var b1 = NeonNarrow(block + 32, out var h1, out var l1);
				var b2 = NeonNarrow(block + 64, out var h2, out var l2);
				var b3 = NeonNarrow(block + 96, out var h3, out var l3);

				Utf8CharacterClassifier.ClassifyNeon(b0, b1, b2, b3, out masks);
				masks.Unicode = Utf8CharacterClassifier.NeonMask(h0, h1, h2, h3);
				masks.UnicodeTrail = Utf8CharacterClassifier.NeonMask(l0, l1, l2, l3);
				return true;
			}

			masks = default;
			return false;
		}

		/// <remarks>Clamps into a stack buffer and classifies it with SWAR: correct, not tuned.</remarks>
		[SkipLocalsInit]
		public static void ClassifyScalar(byte* block, out JsonCharacterMasks masks)
		{
			var units = (ushort*)block;
			var bytes = stackalloc byte[BlockUnits];
			var high = 0ul;
			var low = 0ul;

			for (var i = 0; i < BlockUnits; i++)
			{
				var unit = units[i];

				bytes[i] = (byte)(unit <= 0xFF ? unit : 0xFF);

				if ((unit & 0xFC00) == 0xD800)
					high |= 1ul << i;
				else if ((unit & 0xFC00) == 0xDC00)
					low |= 1ul << i;
			}

			Utf8CharacterClassifier.ClassifyScalar(bytes, out masks);
			masks.Unicode = high;
			masks.UnicodeTrail = low;
		}

		// The bits of the 64 units whose unit & 0xFC00 is `value`
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong Avx2SurrogateMask(v256 u0, v256 u1, v256 u2, v256 u3, short value)
		{
			if (X86.Avx2.IsAvx2Supported == false)
				return 0;

			var low = X86.Avx2.mm256_permute4x64_epi64(
				X86.Avx2.mm256_packs_epi16(Avx2Surrogates(u0, value), Avx2Surrogates(u1, value)), 0xD8);
			var high = X86.Avx2.mm256_permute4x64_epi64(
				X86.Avx2.mm256_packs_epi16(Avx2Surrogates(u2, value), Avx2Surrogates(u3, value)), 0xD8);

			return (uint)X86.Avx2.mm256_movemask_epi8(low) | ((ulong)(uint)X86.Avx2.mm256_movemask_epi8(high) << 32);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v256 Avx2Surrogates(v256 units, short value) =>
			X86.Avx2.IsAvx2Supported
				? X86.Avx2.mm256_cmpeq_epi16(X86.Avx2.mm256_and_si256(units, X86.Avx.mm256_set1_epi16(unchecked((short)0xFC00))),
					X86.Avx.mm256_set1_epi16(value))
				: default;

		// Sixteen units (32 bytes) to sixteen bytes. SSE2 has no unsigned 16-bit min: x - max(x - 0xFF, 0) is
		// min(x, 0xFF). Also ORs the high and low surrogate bits of these units into high and low, from bit `shift`
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 Sse2Narrow(byte* units, ref ulong high, ref ulong low, int shift)
		{
			if (X86.Sse2.IsSse2Supported == false)
				return default;

			var a = MemoryUtils.Load128(units);
			var b = MemoryUtils.Load128(units + 16);
			var clamp = X86.Sse2.set1_epi16(0xFF);
			var top = X86.Sse2.set1_epi16(unchecked((short)0xFC00));
			var highValue = X86.Sse2.set1_epi16(unchecked((short)0xD800));
			var lowValue = X86.Sse2.set1_epi16(unchecked((short)0xDC00));

			var clampedA = X86.Sse2.sub_epi16(a, X86.Sse2.subs_epu16(a, clamp));
			var clampedB = X86.Sse2.sub_epi16(b, X86.Sse2.subs_epu16(b, clamp));

			var topA = X86.Sse2.and_si128(a, top);
			var topB = X86.Sse2.and_si128(b, top);
			var high16 = X86.Sse2.packs_epi16(X86.Sse2.cmpeq_epi16(topA, highValue), X86.Sse2.cmpeq_epi16(topB, highValue));
			var low16 = X86.Sse2.packs_epi16(X86.Sse2.cmpeq_epi16(topA, lowValue), X86.Sse2.cmpeq_epi16(topB, lowValue));

			high |= (ulong)(uint)X86.Sse2.movemask_epi8(high16) << shift;
			low |= (ulong)(uint)X86.Sse2.movemask_epi8(low16) << shift;

			return X86.Sse2.packus_epi16(clampedA, clampedB);
		}

		// Sixteen units (32 bytes) to sixteen bytes, saturating as unsigned; highLanes and lowLanes get 0xFF per high
		// and low surrogate
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 NeonNarrow(byte* units, out v128 highLanes, out v128 lowLanes)
		{
			if (Arm.Neon.IsNeonSupported == false)
			{
				highLanes = default;
				lowLanes = default;
				return default;
			}

			var a = Arm.Neon.vld1q_u8(units);
			var b = Arm.Neon.vld1q_u8(units + 16);
			var top = Arm.Neon.vdupq_n_u16(0xFC00);
			var highValue = Arm.Neon.vdupq_n_u16(0xD800);
			var lowValue = Arm.Neon.vdupq_n_u16(0xDC00);
			var topA = Arm.Neon.vandq_u16(a, top);
			var topB = Arm.Neon.vandq_u16(b, top);

			// vcombine of two narrowed halves rather than vmovn_high/vqmovn_high, which are AArch64-only
			highLanes = Arm.Neon.vcombine_u8(Arm.Neon.vmovn_u16(Arm.Neon.vceqq_u16(topA, highValue)),
				Arm.Neon.vmovn_u16(Arm.Neon.vceqq_u16(topB, highValue)));
			lowLanes = Arm.Neon.vcombine_u8(Arm.Neon.vmovn_u16(Arm.Neon.vceqq_u16(topA, lowValue)),
				Arm.Neon.vmovn_u16(Arm.Neon.vceqq_u16(topB, lowValue)));

			return Arm.Neon.vcombine_u8(Arm.Neon.vqmovn_u16(a), Arm.Neon.vqmovn_u16(b));
		}
	}
}
