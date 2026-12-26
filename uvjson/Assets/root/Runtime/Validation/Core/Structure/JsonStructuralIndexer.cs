using System.Runtime.CompilerServices;
using Unity.Burst.Intrinsics;
using Unity.Mathematics;
using static Unity.Burst.Intrinsics.X86;

namespace Saesentsessis.Json.Schema.Validation.Core.Structure
{
	/// <summary>
	/// Turns structural bitmasks into a list of unit positions (simdjson's "flatten"), for a stage 2 that walks an
	/// index instead of the masks.
	/// </summary>
	/// <remarks>
	/// Two ways, chosen per block by its structural count. A sparse block takes one <c>tzcnt</c> per structural
	/// (<see cref="FlattenBits"/>). A dense one goes a byte of the mask at a time (<see cref="FlattenBytesAvx2"/>,
	/// <see cref="FlattenBytesSse41"/>, <see cref="FlattenBytesNeon"/>): the byte's bit positions come from <see cref="BytePositions"/>, are widened to
	/// eight entries and stored at once, and the output advances by the byte's bit count, so its cost doesn't grow
	/// with the count. <c>tzcnt</c> runs on one execution port only on Intel cores, which bounds the first way at
	/// about a cycle per structural.
	/// </remarks>
	internal static unsafe class JsonStructuralIndexer
	{
		/// <summary>
		/// Entries past the written ones that <see cref="Flatten"/> may overwrite: the output buffer needs this much
		/// room after its last valid entry.
		/// </summary>
		public const int Slack = 16;

		/// <summary>Blocks with more structurals than this go a byte at a time with AVX2 (measured: on sparser blocks
		/// the tzcnt path is as fast or faster).</summary>
		public const int DenseThresholdAvx2 = 16;

		/// <summary>The same with SSE4.1, whose two half-width stores per byte lose up to about 24 structurals.</summary>
		public const int DenseThresholdSse41 = 24;

		/// <summary>The same with NEON.</summary>
		public const int DenseThresholdNeon = 24;

		/// <summary>
		/// Writes <paramref name="position"/> plus the index of every set bit of <paramref name="bits"/>, lowest first.
		/// Returns the end of the written entries.
		/// </summary>
		/// <remarks>May write up to <see cref="Slack"/> - 1 garbage entries after the returned end.</remarks>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static uint* Flatten(uint* output, uint position, ulong bits)
		{
			var count = math.countbits(bits);

			if (Avx2.IsAvx2Supported)
			{
				if (count > DenseThresholdAvx2)
					return FlattenBytesAvx2(output, position, bits, count);
			}
			else if (Sse4_1.IsSse41Supported && count > DenseThresholdSse41)
				return FlattenBytesSse41(output, position, bits, count);
			else if (Arm.Neon.IsNeonSupported && count > DenseThresholdNeon)
				return FlattenBytesNeon(output, position, bits, count);

			return FlattenBits(output, position, bits, count);
		}

		/// <summary>One <c>tzcnt</c> per set bit, in unconditional groups of eight while the count allows.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static uint* FlattenBits(uint* output, uint position, ulong bits, int count)
		{
			for (var i = 0; i < 8; i++)
			{
				output[i] = position + (uint)math.tzcnt(bits);
				bits &= bits - 1;
			}

			if (count > 8)
			{
				for (var i = 8; i < 16; i++)
				{
					output[i] = position + (uint)math.tzcnt(bits);
					bits &= bits - 1;
				}

				if (count > 16)
				{
					var next = output + 16;

					while (bits != 0)
					{
						*next++ = position + (uint)math.tzcnt(bits);
						bits &= bits - 1;
					}
				}
			}

			return output + count;
		}

		/// <summary>A byte of the mask at a time, eight entries per store (AVX2). Writes up to 7 entries past the end.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static uint* FlattenBytesAvx2(uint* output, uint position, ulong bits, int count)
		{
			if (Avx2.IsAvx2Supported)
			{
				var end = output + count;
				var offsets = new v256(position);
				var step = new v256(8u);

				for (var k = 0; k < 8; k++)
				{
					var b = (int)(bits >> (8 * k)) & 0xFF;
					var positions = Avx2.mm256_cvtepu8_epi32(new v128(BytePositions[b], 0UL));

					Avx.mm256_storeu_si256(output, Avx2.mm256_add_epi32(positions, offsets));
					output += math.countbits(b);
					offsets = Avx2.mm256_add_epi32(offsets, step);
				}

				return end;
			}

			return FlattenBits(output, position, bits, count);
		}

		/// <summary>A byte of the mask at a time, four entries per store (SSE4.1). Writes up to 7 entries past the end.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static uint* FlattenBytesSse41(uint* output, uint position, ulong bits, int count)
		{
			if (Sse4_1.IsSse41Supported)
			{
				var end = output + count;
				var offsets = new v128(position);
				var step = new v128(8u);

				for (var k = 0; k < 8; k++)
				{
					var b = (int)(bits >> (8 * k)) & 0xFF;
					var entry = BytePositions[b];
					var low = Sse4_1.cvtepu8_epi32(new v128(entry, 0UL));
					var high = Sse4_1.cvtepu8_epi32(new v128(entry >> 32, 0UL));

					Sse2.storeu_si128(output, Sse2.add_epi32(low, offsets));
					Sse2.storeu_si128(output + 4, Sse2.add_epi32(high, offsets));
					output += math.countbits(b);
					offsets = Sse2.add_epi32(offsets, step);
				}

				return end;
			}

			return FlattenBits(output, position, bits, count);
		}

		/// <summary>A byte of the mask at a time, four entries per store (NEON). Writes up to 7 entries past the end.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static uint* FlattenBytesNeon(uint* output, uint position, ulong bits, int count)
		{
			if (Arm.Neon.IsNeonSupported)
			{
				// A bit count goes through a vector register on ARM, so all eight are taken at once. The multiplication
				// makes byte k the sum of the bytes before it: where the k-th group of entries starts
				var starts = (Arm.Neon.vcnt_u8(new v64(bits)).ULong0 * 0x0101_0101_0101_0101UL) << 8;
				var offsets = Arm.Neon.vdupq_n_u32(position);
				var step = Arm.Neon.vdupq_n_u32(8);

				for (var k = 0; k < 8; k++)
				{
					var target = output + ((starts >> (8 * k)) & 0xFF);
					var positions = Arm.Neon.vmovl_u8(new v64(BytePositions[(int)(bits >> (8 * k)) & 0xFF]));

					Arm.Neon.vst1q_u32(target, Arm.Neon.vaddw_u16(offsets, Arm.Neon.vget_low_u16(positions)));
					Arm.Neon.vst1q_u32(target + 4, Arm.Neon.vaddw_high_u16(offsets, positions));
					offsets = Arm.Neon.vaddq_u32(offsets, step);
				}

				return output + count;
			}

			return FlattenBits(output, position, bits, count);
		}

		/// <summary>
		/// For each byte value, the positions (0-7) of its set bits, lowest first, one per byte of the entry; the
		/// bytes past the bit count are 0.
		/// </summary>
		private static readonly ulong[] BytePositions =
		{
			0x0000000000000000UL, 0x0000000000000000UL, 0x0000000000000001UL, 0x0000000000000100UL,
			0x0000000000000002UL, 0x0000000000000200UL, 0x0000000000000201UL, 0x0000000000020100UL,
			0x0000000000000003UL, 0x0000000000000300UL, 0x0000000000000301UL, 0x0000000000030100UL,
			0x0000000000000302UL, 0x0000000000030200UL, 0x0000000000030201UL, 0x0000000003020100UL,
			0x0000000000000004UL, 0x0000000000000400UL, 0x0000000000000401UL, 0x0000000000040100UL,
			0x0000000000000402UL, 0x0000000000040200UL, 0x0000000000040201UL, 0x0000000004020100UL,
			0x0000000000000403UL, 0x0000000000040300UL, 0x0000000000040301UL, 0x0000000004030100UL,
			0x0000000000040302UL, 0x0000000004030200UL, 0x0000000004030201UL, 0x0000000403020100UL,
			0x0000000000000005UL, 0x0000000000000500UL, 0x0000000000000501UL, 0x0000000000050100UL,
			0x0000000000000502UL, 0x0000000000050200UL, 0x0000000000050201UL, 0x0000000005020100UL,
			0x0000000000000503UL, 0x0000000000050300UL, 0x0000000000050301UL, 0x0000000005030100UL,
			0x0000000000050302UL, 0x0000000005030200UL, 0x0000000005030201UL, 0x0000000503020100UL,
			0x0000000000000504UL, 0x0000000000050400UL, 0x0000000000050401UL, 0x0000000005040100UL,
			0x0000000000050402UL, 0x0000000005040200UL, 0x0000000005040201UL, 0x0000000504020100UL,
			0x0000000000050403UL, 0x0000000005040300UL, 0x0000000005040301UL, 0x0000000504030100UL,
			0x0000000005040302UL, 0x0000000504030200UL, 0x0000000504030201UL, 0x0000050403020100UL,
			0x0000000000000006UL, 0x0000000000000600UL, 0x0000000000000601UL, 0x0000000000060100UL,
			0x0000000000000602UL, 0x0000000000060200UL, 0x0000000000060201UL, 0x0000000006020100UL,
			0x0000000000000603UL, 0x0000000000060300UL, 0x0000000000060301UL, 0x0000000006030100UL,
			0x0000000000060302UL, 0x0000000006030200UL, 0x0000000006030201UL, 0x0000000603020100UL,
			0x0000000000000604UL, 0x0000000000060400UL, 0x0000000000060401UL, 0x0000000006040100UL,
			0x0000000000060402UL, 0x0000000006040200UL, 0x0000000006040201UL, 0x0000000604020100UL,
			0x0000000000060403UL, 0x0000000006040300UL, 0x0000000006040301UL, 0x0000000604030100UL,
			0x0000000006040302UL, 0x0000000604030200UL, 0x0000000604030201UL, 0x0000060403020100UL,
			0x0000000000000605UL, 0x0000000000060500UL, 0x0000000000060501UL, 0x0000000006050100UL,
			0x0000000000060502UL, 0x0000000006050200UL, 0x0000000006050201UL, 0x0000000605020100UL,
			0x0000000000060503UL, 0x0000000006050300UL, 0x0000000006050301UL, 0x0000000605030100UL,
			0x0000000006050302UL, 0x0000000605030200UL, 0x0000000605030201UL, 0x0000060503020100UL,
			0x0000000000060504UL, 0x0000000006050400UL, 0x0000000006050401UL, 0x0000000605040100UL,
			0x0000000006050402UL, 0x0000000605040200UL, 0x0000000605040201UL, 0x0000060504020100UL,
			0x0000000006050403UL, 0x0000000605040300UL, 0x0000000605040301UL, 0x0000060504030100UL,
			0x0000000605040302UL, 0x0000060504030200UL, 0x0000060504030201UL, 0x0006050403020100UL,
			0x0000000000000007UL, 0x0000000000000700UL, 0x0000000000000701UL, 0x0000000000070100UL,
			0x0000000000000702UL, 0x0000000000070200UL, 0x0000000000070201UL, 0x0000000007020100UL,
			0x0000000000000703UL, 0x0000000000070300UL, 0x0000000000070301UL, 0x0000000007030100UL,
			0x0000000000070302UL, 0x0000000007030200UL, 0x0000000007030201UL, 0x0000000703020100UL,
			0x0000000000000704UL, 0x0000000000070400UL, 0x0000000000070401UL, 0x0000000007040100UL,
			0x0000000000070402UL, 0x0000000007040200UL, 0x0000000007040201UL, 0x0000000704020100UL,
			0x0000000000070403UL, 0x0000000007040300UL, 0x0000000007040301UL, 0x0000000704030100UL,
			0x0000000007040302UL, 0x0000000704030200UL, 0x0000000704030201UL, 0x0000070403020100UL,
			0x0000000000000705UL, 0x0000000000070500UL, 0x0000000000070501UL, 0x0000000007050100UL,
			0x0000000000070502UL, 0x0000000007050200UL, 0x0000000007050201UL, 0x0000000705020100UL,
			0x0000000000070503UL, 0x0000000007050300UL, 0x0000000007050301UL, 0x0000000705030100UL,
			0x0000000007050302UL, 0x0000000705030200UL, 0x0000000705030201UL, 0x0000070503020100UL,
			0x0000000000070504UL, 0x0000000007050400UL, 0x0000000007050401UL, 0x0000000705040100UL,
			0x0000000007050402UL, 0x0000000705040200UL, 0x0000000705040201UL, 0x0000070504020100UL,
			0x0000000007050403UL, 0x0000000705040300UL, 0x0000000705040301UL, 0x0000070504030100UL,
			0x0000000705040302UL, 0x0000070504030200UL, 0x0000070504030201UL, 0x0007050403020100UL,
			0x0000000000000706UL, 0x0000000000070600UL, 0x0000000000070601UL, 0x0000000007060100UL,
			0x0000000000070602UL, 0x0000000007060200UL, 0x0000000007060201UL, 0x0000000706020100UL,
			0x0000000000070603UL, 0x0000000007060300UL, 0x0000000007060301UL, 0x0000000706030100UL,
			0x0000000007060302UL, 0x0000000706030200UL, 0x0000000706030201UL, 0x0000070603020100UL,
			0x0000000000070604UL, 0x0000000007060400UL, 0x0000000007060401UL, 0x0000000706040100UL,
			0x0000000007060402UL, 0x0000000706040200UL, 0x0000000706040201UL, 0x0000070604020100UL,
			0x0000000007060403UL, 0x0000000706040300UL, 0x0000000706040301UL, 0x0000070604030100UL,
			0x0000000706040302UL, 0x0000070604030200UL, 0x0000070604030201UL, 0x0007060403020100UL,
			0x0000000000070605UL, 0x0000000007060500UL, 0x0000000007060501UL, 0x0000000706050100UL,
			0x0000000007060502UL, 0x0000000706050200UL, 0x0000000706050201UL, 0x0000070605020100UL,
			0x0000000007060503UL, 0x0000000706050300UL, 0x0000000706050301UL, 0x0000070605030100UL,
			0x0000000706050302UL, 0x0000070605030200UL, 0x0000070605030201UL, 0x0007060503020100UL,
			0x0000000007060504UL, 0x0000000706050400UL, 0x0000000706050401UL, 0x0000070605040100UL,
			0x0000000706050402UL, 0x0000070605040200UL, 0x0000070605040201UL, 0x0007060504020100UL,
			0x0000000706050403UL, 0x0000070605040300UL, 0x0000070605040301UL, 0x0007060504030100UL,
			0x0000070605040302UL, 0x0007060504030200UL, 0x0007060504030201UL, 0x0706050403020100UL,
		};
	}
}
