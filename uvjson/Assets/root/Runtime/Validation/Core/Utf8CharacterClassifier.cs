using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Utils;
using Unity.Burst.Intrinsics;

namespace Saesentsessis.Json.Schema.Validation.Core
{
	/// <summary>
	/// The UTF-8 half of stage 1: the <see cref="JsonCharacterMasks"/> of a 64-byte block. AVX2, SSE2 and NEON
	/// (Armv8.2) compare the block against each character; the scalar fallback does the same with SWAR on 8-byte
	/// words.
	/// </summary>
	/// <remarks>
	/// Only ASCII characters are classified, so a UTF-8 lead or continuation byte (0x80 and up) is never an operator,
	/// whitespace, quote or backslash. The per-instruction-set methods return false where their instructions are
	/// unavailable; the tests call each one directly.
	/// </remarks>
	internal static unsafe class Utf8CharacterClassifier
	{
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void Classify(byte* block, out JsonCharacterMasks masks)
		{
			if (X86.Avx2.IsAvx2Supported)
				ClassifyAvx2(block, out masks);
			else if (X86.Ssse3.IsSsse3Supported)
				ClassifySsse3(block, out masks);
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
				return ClassifyAvx2(MemoryUtils.Load256(block), MemoryUtils.Load256(block + 32), out masks);

			masks = default;
			return false;
		}

		/// <summary>The AVX2 classification of 64 bytes already in registers (also UTF-16 narrowed to bytes).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static bool ClassifyAvx2(v256 low, v256 high, out JsonCharacterMasks masks)
		{
			if (X86.Avx2.IsAvx2Supported)
			{
				masks.Quote = Avx2Mask(Avx2Equals(low, '"'), Avx2Equals(high, '"'));
				masks.Backslash = Avx2Mask(Avx2Equals(low, '\\'), Avx2Equals(high, '\\'));
				masks.Control = Avx2Mask(Avx2Control(low), Avx2Control(high));
				masks.Operator = Avx2Mask(Avx2LookupOperators(low), Avx2LookupOperators(high)) & ~masks.Control;
				masks.Whitespace = Avx2Mask(Avx2LookupWhitespace(low), Avx2LookupWhitespace(high));
				masks.Unicode = Avx2Mask(low, high);
				masks.UnicodeTrail = 0;
				return true;
			}

			masks = default;
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool ClassifySsse3(byte* block, out JsonCharacterMasks masks)
		{
			if (X86.Ssse3.IsSsse3Supported)
				return ClassifySsse3(MemoryUtils.Load128(block), MemoryUtils.Load128(block + 16),
					MemoryUtils.Load128(block + 32), MemoryUtils.Load128(block + 48), out masks);

			masks = default;
			return false;
		}

		/// <summary>
		/// The SSSE3 classification (SSE2 with table lookups for operators and whitespace) of 64 bytes already in
		/// registers (also UTF-16 narrowed to bytes).
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static bool ClassifySsse3(v128 b0, v128 b1, v128 b2, v128 b3, out JsonCharacterMasks masks)
		{
			if (X86.Ssse3.IsSsse3Supported)
			{
				masks.Quote = Sse2Mask(Sse2Equals(b0, '"'), Sse2Equals(b1, '"'), Sse2Equals(b2, '"'), Sse2Equals(b3, '"'));
				masks.Backslash = Sse2Mask(Sse2Equals(b0, '\\'), Sse2Equals(b1, '\\'), Sse2Equals(b2, '\\'),
					Sse2Equals(b3, '\\'));
				masks.Control = Sse2Mask(Sse2Control(b0), Sse2Control(b1), Sse2Control(b2), Sse2Control(b3));
				masks.Operator = Sse2Mask(Ssse3LookupOperators(b0), Ssse3LookupOperators(b1), Ssse3LookupOperators(b2),
					Ssse3LookupOperators(b3)) & ~masks.Control;
				masks.Whitespace = Sse2Mask(Ssse3LookupWhitespace(b0), Ssse3LookupWhitespace(b1),
					Ssse3LookupWhitespace(b2), Ssse3LookupWhitespace(b3));
				masks.Unicode = Sse2Mask(b0, b1, b2, b3);
				masks.UnicodeTrail = 0;
				return true;
			}

			masks = default;
			return false;
		}

		/// <summary>SSSE3 where available, else SSE2, on 64 bytes in registers (the UTF-16 classifier's x86 path).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void ClassifySse(v128 b0, v128 b1, v128 b2, v128 b3, out JsonCharacterMasks masks)
		{
			if (X86.Ssse3.IsSsse3Supported)
				ClassifySsse3(b0, b1, b2, b3, out masks);
			else
				ClassifySse2(b0, b1, b2, b3, out masks);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool ClassifySse2(byte* block, out JsonCharacterMasks masks)
		{
			if (X86.Sse2.IsSse2Supported)
				return ClassifySse2(MemoryUtils.Load128(block), MemoryUtils.Load128(block + 16),
					MemoryUtils.Load128(block + 32), MemoryUtils.Load128(block + 48), out masks);

			masks = default;
			return false;
		}

		/// <summary>The SSE2 classification of 64 bytes already in registers (also UTF-16 narrowed to bytes).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static bool ClassifySse2(v128 b0, v128 b1, v128 b2, v128 b3, out JsonCharacterMasks masks)
		{
			if (X86.Sse2.IsSse2Supported)
			{
				masks.Quote = Sse2Mask(Sse2Equals(b0, '"'), Sse2Equals(b1, '"'), Sse2Equals(b2, '"'), Sse2Equals(b3, '"'));
				masks.Backslash = Sse2Mask(Sse2Equals(b0, '\\'), Sse2Equals(b1, '\\'), Sse2Equals(b2, '\\'),
					Sse2Equals(b3, '\\'));
				masks.Operator = Sse2Mask(Sse2Operators(b0), Sse2Operators(b1), Sse2Operators(b2), Sse2Operators(b3));
				masks.Whitespace = Sse2Mask(Sse2Whitespace(b0), Sse2Whitespace(b1), Sse2Whitespace(b2),
					Sse2Whitespace(b3));
				masks.Control = Sse2Mask(Sse2Control(b0), Sse2Control(b1), Sse2Control(b2), Sse2Control(b3));
				masks.Unicode = Sse2Mask(b0, b1, b2, b3);
				masks.UnicodeTrail = 0;
				return true;
			}

			masks = default;
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool ClassifyNeon(byte* block, out JsonCharacterMasks masks)
		{
			if (Arm.Neon.IsNeonSupported)
				return ClassifyNeon(Arm.Neon.vld1q_u8(block), Arm.Neon.vld1q_u8(block + 16),
					Arm.Neon.vld1q_u8(block + 32), Arm.Neon.vld1q_u8(block + 48), out masks);

			masks = default;
			return false;
		}

		/// <summary>The NEON classification of 64 bytes already in registers (also UTF-16 narrowed to bytes).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static bool ClassifyNeon(v128 b0, v128 b1, v128 b2, v128 b3, out JsonCharacterMasks masks)
		{
			if (Arm.Neon.IsNeonSupported)
			{
				masks.Quote = NeonMask(NeonEquals(b0, '"'), NeonEquals(b1, '"'), NeonEquals(b2, '"'), NeonEquals(b3, '"'));
				masks.Backslash = NeonMask(NeonEquals(b0, '\\'), NeonEquals(b1, '\\'), NeonEquals(b2, '\\'),
					NeonEquals(b3, '\\'));
				masks.Operator = NeonMask(NeonOperators(b0), NeonOperators(b1), NeonOperators(b2), NeonOperators(b3));
				masks.Whitespace = NeonMask(NeonWhitespace(b0), NeonWhitespace(b1), NeonWhitespace(b2),
					NeonWhitespace(b3));
				masks.Control = NeonMask(NeonControl(b0), NeonControl(b1), NeonControl(b2), NeonControl(b3));
				masks.Unicode = NeonMask(NeonHigh(b0), NeonHigh(b1), NeonHigh(b2), NeonHigh(b3));
				masks.UnicodeTrail = 0;
				return true;
			}

			masks = default;
			return false;
		}

		public static void ClassifyScalar(byte* block, out JsonCharacterMasks masks)
		{
			masks = default;

			for (var word = 0; word < 8; word++)
			{
				var w = MemoryUtils.Load64(block + word * 8);
				var shift = word * 8;

				masks.Quote |= SwarMask(SwarEquals(w, '"')) << shift;
				masks.Backslash |= SwarMask(SwarEquals(w, '\\')) << shift;
				masks.Operator |= SwarMask(SwarOperators(w)) << shift;
				masks.Whitespace |= SwarMask(SwarWhitespace(w)) << shift;
				masks.Control |= SwarMask(SwarEquals(w & (LowBits * 0xE0), '\0')) << shift;
				masks.Unicode |= SwarMask(w & (LowBits * 0x80)) << shift;
			}
		}

		#region AVX2

		// Every helper repeats its instruction-set guard: Burst checks a helper's intrinsics before inlining it, so
		// a guard in the caller alone is a compile error on targets without the instructions (BC1200).

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v256 Avx2Equals(v256 bytes, char c) =>
			X86.Avx2.IsAvx2Supported ? X86.Avx2.mm256_cmpeq_epi8(bytes, X86.Avx.mm256_set1_epi8((byte)c)) : default;

		// '[' and ']' are '{' and '}' with bit 5 clear; ',' and ':' are compared as they are (0x0C | 0x20 is ',')
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v256 Avx2Operators(v256 bytes)
		{
			if (X86.Avx2.IsAvx2Supported == false)
				return default;

			var folded = X86.Avx2.mm256_or_si256(bytes, X86.Avx.mm256_set1_epi8(0x20));

			return X86.Avx2.mm256_or_si256(
				X86.Avx2.mm256_or_si256(Avx2Equals(folded, '{'), Avx2Equals(folded, '}')),
				X86.Avx2.mm256_or_si256(Avx2Equals(bytes, ','), Avx2Equals(bytes, ':')));
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v256 Avx2Whitespace(v256 bytes) =>
			X86.Avx2.IsAvx2Supported == false ? default : X86.Avx2.mm256_or_si256(
				X86.Avx2.mm256_or_si256(Avx2Equals(bytes, ' '), Avx2Equals(bytes, '\t')),
				X86.Avx2.mm256_or_si256(Avx2Equals(bytes, '\n'), Avx2Equals(bytes, '\r')));

		// Table lookups (simdjson's classification): pshufb picks the table entry by the low nibble (0 for bytes of 0x80
		// and up), and the byte is whitespace or an operator when it equals its entry. The whitespace table holds each
		// whitespace character at its low nibble and values no byte can match elsewhere. The operator table holds ':',
		// '{', ',' and '}' and is compared with the byte | 0x20, which also folds '[' and ']'; that folding also maps
		// the control characters 0x1A and 0x0C onto ':' and ',', so callers clear the control mask from the result.

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v256 Avx2LookupWhitespace(v256 bytes) =>
			X86.Avx2.IsAvx2Supported
				? X86.Avx2.mm256_cmpeq_epi8(bytes, X86.Avx2.mm256_shuffle_epi8(new v256(WhitespaceTable, WhitespaceTable), bytes))
				: default;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v256 Avx2LookupOperators(v256 bytes) =>
			X86.Avx2.IsAvx2Supported
				? X86.Avx2.mm256_cmpeq_epi8(X86.Avx2.mm256_or_si256(bytes, X86.Avx.mm256_set1_epi8(0x20)),
					X86.Avx2.mm256_shuffle_epi8(new v256(OperatorTable, OperatorTable), bytes))
				: default;

		// Bytes up to 0x1F: max(x, 0x1F) is 0x1F
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v256 Avx2Control(v256 bytes) =>
			X86.Avx2.IsAvx2Supported
				? X86.Avx2.mm256_cmpeq_epi8(X86.Avx2.mm256_max_epu8(bytes, X86.Avx.mm256_set1_epi8(0x1F)),
					X86.Avx.mm256_set1_epi8(0x1F))
				: default;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong Avx2Mask(v256 low, v256 high) =>
			X86.Avx2.IsAvx2Supported == false ? 0 : (uint)X86.Avx2.mm256_movemask_epi8(low) | ((ulong)(uint)X86.Avx2.mm256_movemask_epi8(high) << 32);

		// Lookup tables (AVX2 and SSSE3)

		// Indexed by the low nibble: ' ' at 0, '\t' at 9, '\n' at 10, '\r' at 13; every other entry differs from all
		// bytes with that low nibble (100 = 0x64 sits at nibbles other than 4, 17, 113, 2 and 112 likewise)
		private static v128 WhitespaceTable =>
			new v128(0x20, 100, 100, 100, 17, 100, 113, 2, 100, 0x09, 0x0A, 112, 100, 0x0D, 100, 100);

		// ':' at 10, '{' at 11, ',' at 12, '}' at 13; zero, which no byte | 0x20 equals, elsewhere
		private static v128 OperatorTable => new v128(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x3A, 0x7B, 0x2C, 0x7D, 0, 0);

		#endregion

		#region SSSE3

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 Ssse3LookupWhitespace(v128 bytes) =>
			X86.Ssse3.IsSsse3Supported
				? X86.Sse2.cmpeq_epi8(bytes, X86.Ssse3.shuffle_epi8(WhitespaceTable, bytes))
				: default;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 Ssse3LookupOperators(v128 bytes) =>
			X86.Ssse3.IsSsse3Supported
				? X86.Sse2.cmpeq_epi8(X86.Sse2.or_si128(bytes, X86.Sse2.set1_epi8(0x20)),
					X86.Ssse3.shuffle_epi8(OperatorTable, bytes))
				: default;

		#endregion

		#region SSE2

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 Sse2Equals(v128 bytes, char c) =>
			X86.Sse2.IsSse2Supported ? X86.Sse2.cmpeq_epi8(bytes, X86.Sse2.set1_epi8((sbyte)c)) : default;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 Sse2Operators(v128 bytes)
		{
			if (X86.Sse2.IsSse2Supported == false)
				return default;

			var folded = X86.Sse2.or_si128(bytes, X86.Sse2.set1_epi8(0x20));

			return X86.Sse2.or_si128(
				X86.Sse2.or_si128(Sse2Equals(folded, '{'), Sse2Equals(folded, '}')),
				X86.Sse2.or_si128(Sse2Equals(bytes, ','), Sse2Equals(bytes, ':')));
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 Sse2Whitespace(v128 bytes) =>
			X86.Sse2.IsSse2Supported == false ? default : X86.Sse2.or_si128(
				X86.Sse2.or_si128(Sse2Equals(bytes, ' '), Sse2Equals(bytes, '\t')),
				X86.Sse2.or_si128(Sse2Equals(bytes, '\n'), Sse2Equals(bytes, '\r')));

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 Sse2Control(v128 bytes) =>
			X86.Sse2.IsSse2Supported
				? X86.Sse2.cmpeq_epi8(X86.Sse2.max_epu8(bytes, X86.Sse2.set1_epi8(0x1F)), X86.Sse2.set1_epi8(0x1F))
				: default;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong Sse2Mask(v128 b0, v128 b1, v128 b2, v128 b3) =>
			X86.Sse2.IsSse2Supported == false ? 0 : (ulong)(uint)X86.Sse2.movemask_epi8(b0) | ((ulong)(uint)X86.Sse2.movemask_epi8(b1) << 16) |
			((ulong)(uint)X86.Sse2.movemask_epi8(b2) << 32) | ((ulong)(uint)X86.Sse2.movemask_epi8(b3) << 48);

		#endregion

		#region NEON

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 NeonEquals(v128 bytes, char c) =>
			Arm.Neon.IsNeonSupported ? Arm.Neon.vceqq_u8(bytes, Arm.Neon.vdupq_n_u8((byte)c)) : default;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 NeonOperators(v128 bytes)
		{
			if (Arm.Neon.IsNeonSupported == false)
				return default;

			var folded = Arm.Neon.vorrq_u8(bytes, Arm.Neon.vdupq_n_u8(0x20));

			return Arm.Neon.vorrq_u8(
				Arm.Neon.vorrq_u8(NeonEquals(folded, '{'), NeonEquals(folded, '}')),
				Arm.Neon.vorrq_u8(NeonEquals(bytes, ','), NeonEquals(bytes, ':')));
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 NeonWhitespace(v128 bytes) =>
			Arm.Neon.IsNeonSupported == false ? default : Arm.Neon.vorrq_u8(
				Arm.Neon.vorrq_u8(NeonEquals(bytes, ' '), NeonEquals(bytes, '\t')),
				Arm.Neon.vorrq_u8(NeonEquals(bytes, '\n'), NeonEquals(bytes, '\r')));

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 NeonControl(v128 bytes) =>
			Arm.Neon.IsNeonSupported
				? Arm.Neon.vcltq_u8(bytes, Arm.Neon.vdupq_n_u8(0x20))
				: default;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 NeonHigh(v128 bytes) =>
			Arm.Neon.IsNeonSupported
				? Arm.Neon.vcgeq_u8(bytes, Arm.Neon.vdupq_n_u8(0x80))
				: default;

		// No movemask on NEON: weight each lane by its bit, then add neighbouring lanes pairwise three times. Guarded by
		// IsNeonSupported alone: IsNeonArmv82FeaturesSupported means the Armv8.2 extensions (dot product, crypto,
		// RDMA), which a plain ARMv8 Android build lacks, so that guard left NEON unused there
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static ulong NeonMask(v128 b0, v128 b1, v128 b2, v128 b3)
		{
			if (Arm.Neon.IsNeonSupported == false)
				return 0;

			var weights = new v128(0x8040_2010_0804_0201ul, 0x8040_2010_0804_0201ul);

			// 64-bit pairwise adds (no AArch64-only intrinsics, although Burst 1.8 runs the scalar path on ARMv7 anyway):
			// pairs, then quads, then each 8-lane sum is one mask byte
			var pairs0 = NeonPairs(Arm.Neon.vandq_u8(b0, weights));
			var pairs1 = NeonPairs(Arm.Neon.vandq_u8(b1, weights));
			var pairs2 = NeonPairs(Arm.Neon.vandq_u8(b2, weights));
			var pairs3 = NeonPairs(Arm.Neon.vandq_u8(b3, weights));

			var sums = Arm.Neon.vpadd_u8(Arm.Neon.vpadd_u8(pairs0, pairs1), Arm.Neon.vpadd_u8(pairs2, pairs3));

			return sums.ULong0;
		}

		// The sums of neighbouring lanes of 16 bytes, as 8 bytes
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v64 NeonPairs(v128 lanes)
		{
			if (Arm.Neon.IsNeonSupported == false)
				return default;

			return Arm.Neon.vpadd_u8(Arm.Neon.vget_low_u8(lanes), Arm.Neon.vget_high_u8(lanes));
		}

		#endregion

		#region Scalar (SWAR)

		private const ulong LowBits = 0x0101_0101_0101_0101;
		private const ulong SevenBits = 0x7F7F_7F7F_7F7F_7F7F;

		// 0x80 in each byte of w that equals c, exactly (no false positives from borrows)
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong SwarEquals(ulong w, char c)
		{
			var x = w ^ (LowBits * (byte)c);

			return ~(((x & SevenBits) + SevenBits) | x | SevenBits);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong SwarOperators(ulong w)
		{
			var folded = w | (LowBits * 0x20);

			return SwarEquals(folded, '{') | SwarEquals(folded, '}') | SwarEquals(w, ',') | SwarEquals(w, ':');
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong SwarWhitespace(ulong w) =>
			SwarEquals(w, ' ') | SwarEquals(w, '\t') | SwarEquals(w, '\n') | SwarEquals(w, '\r');

		// Bit k of the result is the top bit of byte k
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong SwarMask(ulong highBits) => ((highBits >> 7) * 0x0102_0408_1020_4080) >> 56;

		#endregion
	}
}
