using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Utils;
using Saesentsessis.Json.Schema.Validation.Core.Structure;
using Unity.Burst.CompilerServices;
using Unity.Burst.Intrinsics;

namespace Saesentsessis.Json.Schema.Validation.Core.Characters
{
	/// <summary>
	/// The <see cref="JsonEscapeMasks"/> of a 64-byte block (UTF-16 narrows to bytes first, as for the character
	/// classes). AVX2, SSSE3 and NEON look every byte up in two nibble tables (<see cref="LowNibbleClasses"/>,
	/// <see cref="HighNibbleClasses"/>) and read all four masks off one result; SSE2 compares the bytes; elsewhere a
	/// plain loop does: correct, not tuned.
	/// </summary>
	internal static unsafe class EscapeClassifier
	{
		private const int BlockUnits = JsonBlockReader<Utf8CodeUnits>.BlockUnits;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void ClassifyUtf8(byte* block, out JsonEscapeMasks masks)
		{
			if (X86.Avx2.IsAvx2Supported)
				Avx2(MemoryUtils.Load256(block), MemoryUtils.Load256(block + 32), out masks);
			else if (X86.Ssse3.IsSsse3Supported)
				Ssse3(MemoryUtils.Load128(block), MemoryUtils.Load128(block + 16), MemoryUtils.Load128(block + 32),
					MemoryUtils.Load128(block + 48), out masks);
			else if (X86.Sse2.IsSse2Supported)
				Sse2(MemoryUtils.Load128(block), MemoryUtils.Load128(block + 16), MemoryUtils.Load128(block + 32),
					MemoryUtils.Load128(block + 48), out masks);
			else if (Arm.Neon.IsNeonSupported)
				Neon(Arm.Neon.vld1q_u8(block), Arm.Neon.vld1q_u8(block + 16), Arm.Neon.vld1q_u8(block + 32),
					Arm.Neon.vld1q_u8(block + 48), out masks);
			else
				Scalar(block, out masks);
		}

		/// <summary>The AVX2 path alone, for the tests: false where AVX2 is unavailable.</summary>
		internal static bool ClassifyUtf8Avx2(byte* block, out JsonEscapeMasks masks)
		{
			if (X86.Avx2.IsAvx2Supported)
			{
				Avx2(MemoryUtils.Load256(block), MemoryUtils.Load256(block + 32), out masks);
				return true;
			}

			masks = default;
			return false;
		}

		/// <summary>The SSSE3 path alone, for the tests: false where SSSE3 is unavailable.</summary>
		internal static bool ClassifyUtf8Ssse3(byte* block, out JsonEscapeMasks masks)
		{
			if (X86.Ssse3.IsSsse3Supported)
			{
				Ssse3(MemoryUtils.Load128(block), MemoryUtils.Load128(block + 16), MemoryUtils.Load128(block + 32),
					MemoryUtils.Load128(block + 48), out masks);
				return true;
			}

			masks = default;
			return false;
		}

		/// <summary>The SSE2 path alone, for the tests: false where SSE2 is unavailable.</summary>
		internal static bool ClassifyUtf8Sse2(byte* block, out JsonEscapeMasks masks)
		{
			if (X86.Sse2.IsSse2Supported)
			{
				Sse2(MemoryUtils.Load128(block), MemoryUtils.Load128(block + 16), MemoryUtils.Load128(block + 32),
					MemoryUtils.Load128(block + 48), out masks);
				return true;
			}

			masks = default;
			return false;
		}

		/// <summary>The plain loop alone, for the tests.</summary>
		internal static void ClassifyUtf8Scalar(byte* block, out JsonEscapeMasks masks) => Scalar(block, out masks);

		/// <summary>The 64 units at <paramref name="block"/>, each clamped to 0xFF, then as <see cref="ClassifyUtf8"/>.</summary>
		[SkipLocalsInit]
		public static void ClassifyUtf16(byte* block, out JsonEscapeMasks masks)
		{
			if (X86.Avx2.IsAvx2Supported)
			{
				var clamp = X86.Avx.mm256_set1_epi16(0xFF);
				var low = X86.Avx2.mm256_permute4x64_epi64(X86.Avx2.mm256_packus_epi16(
					X86.Avx2.mm256_min_epu16(MemoryUtils.Load256(block), clamp),
					X86.Avx2.mm256_min_epu16(MemoryUtils.Load256(block + 32), clamp)), 0xD8);
				var high = X86.Avx2.mm256_permute4x64_epi64(X86.Avx2.mm256_packus_epi16(
					X86.Avx2.mm256_min_epu16(MemoryUtils.Load256(block + 64), clamp),
					X86.Avx2.mm256_min_epu16(MemoryUtils.Load256(block + 96), clamp)), 0xD8);

				Avx2(low, high, out masks);
				return;
			}

			if (Arm.Neon.IsNeonSupported)
			{
				Neon(NeonMasks.Narrow(Arm.Neon.vld1q_u8(block), Arm.Neon.vld1q_u8(block + 16)),
					NeonMasks.Narrow(Arm.Neon.vld1q_u8(block + 32), Arm.Neon.vld1q_u8(block + 48)),
					NeonMasks.Narrow(Arm.Neon.vld1q_u8(block + 64), Arm.Neon.vld1q_u8(block + 80)),
					NeonMasks.Narrow(Arm.Neon.vld1q_u8(block + 96), Arm.Neon.vld1q_u8(block + 112)), out masks);
				return;
			}

			var units = (ushort*)block;
			var bytes = stackalloc byte[BlockUnits];

			for (var i = 0; i < BlockUnits; i++)
				bytes[i] = (byte)(units[i] <= 0xFF ? units[i] : 0xFF);

			ClassifyUtf8(bytes, out masks);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static void Avx2(v256 low, v256 high, out JsonEscapeMasks masks)
		{
			if (X86.Avx2.IsAvx2Supported)
			{
				var lowClasses = Avx2Classes(low);
				var highClasses = Avx2Classes(high);

				masks.Simple = ~Avx2Mask(Avx2NoneOf(lowClasses, SimpleBits), Avx2NoneOf(highClasses, SimpleBits));
				masks.Hex = ~Avx2Mask(Avx2NoneOf(lowClasses, HexBits), Avx2NoneOf(highClasses, HexBits));

				// The unicode bit (0x10) shifted into each byte's top bit; the d bit (0x80) is the top bit already
				masks.Unicode = Avx2Mask(X86.Avx2.mm256_slli_epi16(lowClasses, 3), X86.Avx2.mm256_slli_epi16(highClasses, 3));
				masks.D = Avx2Mask(lowClasses, highClasses);
				return;
			}

			masks = default;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static void Ssse3(v128 b0, v128 b1, v128 b2, v128 b3, out JsonEscapeMasks masks)
		{
			if (X86.Ssse3.IsSsse3Supported)
			{
				var c0 = Ssse3Classes(b0);
				var c1 = Ssse3Classes(b1);
				var c2 = Ssse3Classes(b2);
				var c3 = Ssse3Classes(b3);

				masks.Simple = ~Sse2Mask(Ssse3NoneOf(c0, SimpleBits), Ssse3NoneOf(c1, SimpleBits),
					Ssse3NoneOf(c2, SimpleBits), Ssse3NoneOf(c3, SimpleBits));
				masks.Hex = ~Sse2Mask(Ssse3NoneOf(c0, HexBits), Ssse3NoneOf(c1, HexBits), Ssse3NoneOf(c2, HexBits),
					Ssse3NoneOf(c3, HexBits));
				masks.Unicode = Sse2Mask(X86.Sse2.slli_epi16(c0, 3), X86.Sse2.slli_epi16(c1, 3), X86.Sse2.slli_epi16(c2, 3),
					X86.Sse2.slli_epi16(c3, 3));
				masks.D = Sse2Mask(c0, c1, c2, c3);
				return;
			}

			masks = default;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static void Sse2(v128 b0, v128 b1, v128 b2, v128 b3, out JsonEscapeMasks masks)
		{
			if (X86.Sse2.IsSse2Supported)
			{
				masks.Simple = Sse2Mask(Sse2Simple(b0), Sse2Simple(b1), Sse2Simple(b2), Sse2Simple(b3));
				masks.Unicode = Sse2Mask(Sse2Equals(b0, 'u'), Sse2Equals(b1, 'u'), Sse2Equals(b2, 'u'), Sse2Equals(b3, 'u'));
				masks.Hex = Sse2Mask(Sse2Hex(b0), Sse2Hex(b1), Sse2Hex(b2), Sse2Hex(b3));
				masks.D = Sse2Mask(Sse2Equals(Sse2Fold(b0), 'd'), Sse2Equals(Sse2Fold(b1), 'd'),
					Sse2Equals(Sse2Fold(b2), 'd'), Sse2Equals(Sse2Fold(b3), 'd'));
				return;
			}

			masks = default;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static void Neon(v128 b0, v128 b1, v128 b2, v128 b3, out JsonEscapeMasks masks)
		{
			if (Arm.Neon.IsNeonSupported)
			{
				var c0 = NeonClasses(b0);
				var c1 = NeonClasses(b1);
				var c2 = NeonClasses(b2);
				var c3 = NeonClasses(b3);

				masks.Simple = NeonMask(c0, c1, c2, c3, SimpleBits);
				masks.Hex = NeonMask(c0, c1, c2, c3, HexBits);

				// One compare each: no bit test needed
				var letterU = Arm.Neon.vdupq_n_u8((byte)'u');
				masks.Unicode = NeonMasks.Of(Arm.Neon.vceqq_u8(b0, letterU), Arm.Neon.vceqq_u8(b1, letterU),
					Arm.Neon.vceqq_u8(b2, letterU), Arm.Neon.vceqq_u8(b3, letterU));
				var firstD = Arm.Neon.vdupq_n_u8(DBit);
				masks.D = NeonMasks.Of(Arm.Neon.vcgeq_u8(c0, firstD), Arm.Neon.vcgeq_u8(c1, firstD),
					Arm.Neon.vcgeq_u8(c2, firstD), Arm.Neon.vcgeq_u8(c3, firstD));
				return;
			}

			masks = default;
		}

		private static void Scalar(byte* block, out JsonEscapeMasks masks)
		{
			masks = default;

			for (var i = 0; i < BlockUnits; i++)
			{
				int c = block[i];
				var bit = 1ul << i;

				if (c == '"' || c == '\\' || c == '/' || c == 'b' || c == 'f' || c == 'n' || c == 'r' || c == 't')
					masks.Simple |= bit;

				if (c == 'u')
					masks.Unicode |= bit;

				if ((uint)(c - '0') <= 9u || (uint)((c | 0x20) - 'a') <= 5u)
					masks.Hex |= bit;

				if ((c | 0x20) == 'd')
					masks.D |= bit;
			}
		}

		#region AVX2

		// Every helper repeats its instruction-set guard (BC1200, see Utf8CharacterClassifier)

		// Each byte's classes: the low-nibble entry AND the high-nibble entry (bytes from 0x80 give 0: the high-nibble
		// entries 8-F are 0)
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v256 Avx2Classes(v256 bytes)
		{
			if (X86.Avx2.IsAvx2Supported == false)
				return default;

			var nibble = X86.Avx.mm256_set1_epi8(0x0F);
			var low = X86.Avx2.mm256_shuffle_epi8(new v256(LowNibbleClasses, LowNibbleClasses),
				X86.Avx2.mm256_and_si256(bytes, nibble));
			var high = X86.Avx2.mm256_shuffle_epi8(new v256(HighNibbleClasses, HighNibbleClasses),
				X86.Avx2.mm256_and_si256(X86.Avx2.mm256_srli_epi16(bytes, 4), nibble));

			return X86.Avx2.mm256_and_si256(low, high);
		}

		// 0xFF where a byte has none of the class bits
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v256 Avx2NoneOf(v256 classes, byte bits) =>
			X86.Avx2.IsAvx2Supported
				? X86.Avx2.mm256_cmpeq_epi8(X86.Avx2.mm256_and_si256(classes, X86.Avx.mm256_set1_epi8(bits)),
					X86.Avx.mm256_setzero_si256())
				: default;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong Avx2Mask(v256 low, v256 high) =>
			X86.Avx2.IsAvx2Supported
				? (uint)X86.Avx2.mm256_movemask_epi8(low) | ((ulong)(uint)X86.Avx2.mm256_movemask_epi8(high) << 32)
				: 0;

		#endregion

		#region SSSE3

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 Ssse3Classes(v128 bytes)
		{
			if (X86.Ssse3.IsSsse3Supported == false)
				return default;

			var nibble = X86.Sse2.set1_epi8(0x0F);
			var low = X86.Ssse3.shuffle_epi8(LowNibbleClasses, X86.Sse2.and_si128(bytes, nibble));
			var high = X86.Ssse3.shuffle_epi8(HighNibbleClasses, X86.Sse2.and_si128(X86.Sse2.srli_epi16(bytes, 4), nibble));

			return X86.Sse2.and_si128(low, high);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 Ssse3NoneOf(v128 classes, byte bits) =>
			X86.Ssse3.IsSsse3Supported
				? X86.Sse2.cmpeq_epi8(X86.Sse2.and_si128(classes, X86.Sse2.set1_epi8((sbyte)bits)), X86.Sse2.setzero_si128())
				: default;

		#endregion

		#region NEON

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 NeonClasses(v128 bytes)
		{
			if (Arm.Neon.IsNeonSupported == false)
				return default;

			var low = Arm.Neon.vqtbl1q_u8(LowNibbleClasses, Arm.Neon.vandq_u8(bytes, Arm.Neon.vdupq_n_u8(0x0F)));
			var high = Arm.Neon.vqtbl1q_u8(HighNibbleClasses, Arm.Neon.vshrq_n_u8(bytes, 4));

			return Arm.Neon.vandq_u8(low, high);
		}

		// The bytes that have any of the class bits
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong NeonMask(v128 c0, v128 c1, v128 c2, v128 c3, byte bits)
		{
			if (Arm.Neon.IsNeonSupported == false)
				return 0;

			var any = Arm.Neon.vdupq_n_u8(bits);

			return NeonMasks.Of(Arm.Neon.vtstq_u8(c0, any), Arm.Neon.vtstq_u8(c1, any), Arm.Neon.vtstq_u8(c2, any),
				Arm.Neon.vtstq_u8(c3, any));
		}

		#endregion

		#region Class tables

		// A byte's classes are LowNibbleClasses[byte & 0xF] & HighNibbleClasses[byte >> 4]; each bit is a class that is
		// a set of high nibbles times a set of low nibbles:
		//   0x01 quote, slash (2 x 2, F)    0x02 backslash (5 x C)    0x04 b f n (6 x 2, 6, E)    0x08 r t (7 x 2, 4)
		//   0x10 u (7 x 5)    0x20 0-9 (3 x 0-9)    0x40 A-F a-f (4, 6 x 1-6)    0x80 D d (4, 6 x 4)
		private const byte SimpleBits = 0x0F;
		private const byte HexBits = 0x60;
		private const byte DBit = 0x80;

		private static v128 LowNibbleClasses => new v128(
			(byte)0x20, 0x60, 0x6D, 0x60, 0xE8, 0x70, 0x64, 0x20, 0x20, 0x20, 0x00, 0x00, 0x02, 0x00, 0x04, 0x01);

		private static v128 HighNibbleClasses => new v128(
			(byte)0x00, 0x00, 0x01, 0x20, 0xC0, 0x02, 0xC4, 0x18, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00);

		#endregion

		#region SSE2

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 Sse2Equals(v128 bytes, char c) =>
			X86.Sse2.IsSse2Supported ? X86.Sse2.cmpeq_epi8(bytes, X86.Sse2.set1_epi8((sbyte)c)) : default;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 Sse2Fold(v128 bytes) =>
			X86.Sse2.IsSse2Supported ? X86.Sse2.or_si128(bytes, X86.Sse2.set1_epi8(0x20)) : default;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 Sse2InRange(v128 bytes, sbyte first, sbyte count)
		{
			if (X86.Sse2.IsSse2Supported == false)
				return default;

			var offset = X86.Sse2.sub_epi8(bytes, X86.Sse2.set1_epi8(first));

			return X86.Sse2.cmpeq_epi8(X86.Sse2.min_epu8(offset, X86.Sse2.set1_epi8(count)), offset);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 Sse2Simple(v128 bytes) =>
			X86.Sse2.IsSse2Supported == false ? default : X86.Sse2.or_si128(
				X86.Sse2.or_si128(
					X86.Sse2.or_si128(Sse2Equals(bytes, '"'), Sse2Equals(bytes, '\\')),
					X86.Sse2.or_si128(Sse2Equals(bytes, '/'), Sse2Equals(bytes, 'b'))),
				X86.Sse2.or_si128(
					X86.Sse2.or_si128(Sse2Equals(bytes, 'f'), Sse2Equals(bytes, 'n')),
					X86.Sse2.or_si128(Sse2Equals(bytes, 'r'), Sse2Equals(bytes, 't'))));

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v128 Sse2Hex(v128 bytes) =>
			X86.Sse2.IsSse2Supported
				? X86.Sse2.or_si128(Sse2InRange(bytes, (sbyte)'0', 9), Sse2InRange(Sse2Fold(bytes), (sbyte)'a', 5))
				: default;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong Sse2Mask(v128 b0, v128 b1, v128 b2, v128 b3) =>
			X86.Sse2.IsSse2Supported
				? (ulong)(uint)X86.Sse2.movemask_epi8(b0) | ((ulong)(uint)X86.Sse2.movemask_epi8(b1) << 16) |
				  ((ulong)(uint)X86.Sse2.movemask_epi8(b2) << 32) | ((ulong)(uint)X86.Sse2.movemask_epi8(b3) << 48)
				: 0;

		#endregion
	}
}
