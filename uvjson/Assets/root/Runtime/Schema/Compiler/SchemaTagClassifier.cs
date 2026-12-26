using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Utils;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Unity.Burst.Intrinsics;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Compiler
{
	/// <summary>The characters that matter for finding tags in schema text, 64 bytes at a time.</summary>
	internal static unsafe class SchemaTagClassifier
	{
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void Classify(byte* block, out ulong hash, out ulong quote, out ulong backslash)
		{
			if (X86.Avx2.IsAvx2Supported)
			{
				var low = MemoryUtils.Load256(block);
				var high = MemoryUtils.Load256(block + 32);

				hash = EqualAvx2(low, high, (byte)'#');
				quote = EqualAvx2(low, high, (byte)'"');
				backslash = EqualAvx2(low, high, (byte)'\\');
			}
			else if (X86.Sse2.IsSse2Supported)
			{
				hash = EqualSse2(block, (byte)'#');
				quote = EqualSse2(block, (byte)'"');
				backslash = EqualSse2(block, (byte)'\\');
			}
			else
			{
				ClassifyScalar(block, out hash, out quote, out backslash);
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong EqualAvx2(v256 low, v256 high, byte wanted)
		{
			if (X86.Avx2.IsAvx2Supported)
			{
				var pattern = X86.Avx.mm256_set1_epi8(wanted);

				return (uint)X86.Avx2.mm256_movemask_epi8(X86.Avx2.mm256_cmpeq_epi8(low, pattern)) |
				       (ulong)(uint)X86.Avx2.mm256_movemask_epi8(X86.Avx2.mm256_cmpeq_epi8(high, pattern)) << 32;
			}

			return 0;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong EqualSse2(byte* block, byte wanted)
		{
			if (X86.Sse2.IsSse2Supported)
			{
				var pattern = X86.Sse2.set1_epi8((sbyte)wanted);
				var mask = 0ul;

				for (var i = 3; i >= 0; i--)
					mask = mask << 16 | (uint)X86.Sse2.movemask_epi8(X86.Sse2.cmpeq_epi8(MemoryUtils.Load128(block + i * 16), pattern));

				return mask;
			}

			return 0;
		}

		/// <summary>8 bytes at a time in general registers. ARM too: schemas are compiled in the Editor.</summary>
		public static void ClassifyScalar(byte* block, out ulong hash, out ulong quote, out ulong backslash)
		{
			hash = 0;
			quote = 0;
			backslash = 0;

			for (var i = 56; i >= 0; i -= 8)
			{
				var bytes = *(ulong*)(block + i);

				hash = hash << 8 | TopBits(NarrowText.BytesEqualTo(bytes, (byte)'#'));
				quote = quote << 8 | TopBits(NarrowText.BytesEqualTo(bytes, (byte)'"'));
				backslash = backslash << 8 | TopBits(NarrowText.BytesEqualTo(bytes, (byte)'\\'));
			}
		}

		// The top bit of each byte, the first byte's lowest
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong TopBits(ulong bytes) => (bytes >> 7) * 0x0102_0408_1020_4080ul >> 56;
	}
}
