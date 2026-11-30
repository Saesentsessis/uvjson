using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Utils;
using Unity.Burst.CompilerServices;
using Unity.Burst.Intrinsics;

namespace Saesentsessis.Json.Schema.Validation.Core
{
	/// <summary>
	/// The <see cref="JsonEscapeMasks"/> of a 64-byte block (UTF-16 narrows to bytes first, as for the character
	/// classes). AVX2 and SSE2 compare the bytes; elsewhere a plain loop does: correct, not tuned.
	/// </summary>
	internal static unsafe class EscapeClassifier
	{
		private const int BlockUnits = JsonBlockReader<Utf8CodeUnits>.BlockUnits;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void ClassifyUtf8(byte* block, out JsonEscapeMasks masks)
		{
			if (X86.Avx2.IsAvx2Supported)
				Avx2(MemoryUtils.Load256(block), MemoryUtils.Load256(block + 32), out masks);
			else if (X86.Sse2.IsSse2Supported)
				Sse2(MemoryUtils.Load128(block), MemoryUtils.Load128(block + 16), MemoryUtils.Load128(block + 32),
					MemoryUtils.Load128(block + 48), out masks);
			else
				Scalar(block, out masks);
		}

		/// <summary>The 64 units at <paramref name="block"/>, each clamped to 0xFF, then as <see cref="ClassifyUtf8"/>.</summary>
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
				masks.Simple = Avx2Mask(Avx2Simple(low), Avx2Simple(high));
				masks.Unicode = Avx2Mask(Avx2Equals(low, 'u'), Avx2Equals(high, 'u'));
				masks.Hex = Avx2Mask(Avx2Hex(low), Avx2Hex(high));
				masks.D = Avx2Mask(Avx2Equals(Avx2Fold(low), 'd'), Avx2Equals(Avx2Fold(high), 'd'));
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

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v256 Avx2Equals(v256 bytes, char c) =>
			X86.Avx2.IsAvx2Supported ? X86.Avx2.mm256_cmpeq_epi8(bytes, X86.Avx.mm256_set1_epi8((byte)c)) : default;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v256 Avx2Fold(v256 bytes) =>
			X86.Avx2.IsAvx2Supported ? X86.Avx2.mm256_or_si256(bytes, X86.Avx.mm256_set1_epi8(0x20)) : default;

		// Bytes from `first` up to `first + count`: x - first, unsigned, is at most count
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v256 Avx2InRange(v256 bytes, byte first, byte count)
		{
			if (X86.Avx2.IsAvx2Supported == false)
				return default;

			var offset = X86.Avx2.mm256_sub_epi8(bytes, X86.Avx.mm256_set1_epi8(first));

			return X86.Avx2.mm256_cmpeq_epi8(X86.Avx2.mm256_min_epu8(offset, X86.Avx.mm256_set1_epi8(count)), offset);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v256 Avx2Simple(v256 bytes) =>
			X86.Avx2.IsAvx2Supported == false ? default : X86.Avx2.mm256_or_si256(
				X86.Avx2.mm256_or_si256(
					X86.Avx2.mm256_or_si256(Avx2Equals(bytes, '"'), Avx2Equals(bytes, '\\')),
					X86.Avx2.mm256_or_si256(Avx2Equals(bytes, '/'), Avx2Equals(bytes, 'b'))),
				X86.Avx2.mm256_or_si256(
					X86.Avx2.mm256_or_si256(Avx2Equals(bytes, 'f'), Avx2Equals(bytes, 'n')),
					X86.Avx2.mm256_or_si256(Avx2Equals(bytes, 'r'), Avx2Equals(bytes, 't'))));

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static v256 Avx2Hex(v256 bytes) =>
			X86.Avx2.IsAvx2Supported
				? X86.Avx2.mm256_or_si256(Avx2InRange(bytes, (byte)'0', 9), Avx2InRange(Avx2Fold(bytes), (byte)'a', 5))
				: default;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong Avx2Mask(v256 low, v256 high) =>
			X86.Avx2.IsAvx2Supported
				? (uint)X86.Avx2.mm256_movemask_epi8(low) | ((ulong)(uint)X86.Avx2.mm256_movemask_epi8(high) << 32)
				: 0;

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
