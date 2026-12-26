using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Unity.Burst.Intrinsics;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Validation.Core.Duplicates
{
	/// <summary>
	/// 16 bits of each value of a <see cref="JsonSeenSet"/>. Few enough to compare a new value with sixteen others in one or two
	/// instructions; values with the same tag are nearly always the same.
	/// </summary>
	internal static unsafe class JsonSeenTags
	{
		/// <summary>Tags compared at a time, so this many can be read.</summary>
		public const int WindowTags = 16;

		/// <remarks>All bits of the value count: numbers are values too, and those of a double's bits that differ are often
		/// the high ones only.</remarks>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static ushort Of(ulong value)
		{
			value ^= value >> 32;
			return (ushort)(value ^ value >> 16);
		}

		/// <summary>Whether one of the first <paramref name="count"/> tags, up to 16, is <paramref name="tag"/>.</summary>
		/// <remarks>Always compares all sixteen, so that there is no branch to mispredict. Those past the count are often equal:
		/// they are what the object before this one had.</remarks>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool IsAny(ushort tag, ushort* tags, int count)
		{
			if (X86.Avx2.IsAvx2Supported)
				return IsAnyAvx2(tag, tags, count);

			if (X86.Sse2.IsSse2Supported)
				return IsAnySse2(tag, tags, count);

			if (Arm.Neon.IsNeonSupported)
				return IsAnyNeon(tag, tags, count);

			return IsAnyScalar(tag, tags, count);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static bool IsAnyAvx2(ushort tag, ushort* tags, int count)
		{
			if (X86.Avx2.IsAvx2Supported)
			{
				var equal = X86.Avx2.mm256_cmpeq_epi16(X86.Avx.mm256_set1_epi16((short)tag), X86.Avx.mm256_loadu_si256(tags));

				// 2 bits per tag
				return ((ulong)(uint)X86.Avx2.mm256_movemask_epi8(equal) & ((1ul << (count * 2)) - 1)) != 0;
			}

			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static bool IsAnySse2(ushort tag, ushort* tags, int count)
		{
			if (X86.Sse2.IsSse2Supported)
			{
				var wanted = X86.Sse2.set1_epi16((short)tag);
				var equal = X86.Sse2.packs_epi16(X86.Sse2.cmpeq_epi16(wanted, X86.Sse2.loadu_si128(tags)),
					X86.Sse2.cmpeq_epi16(wanted, X86.Sse2.loadu_si128(tags + 8)));

				return (X86.Sse2.movemask_epi8(equal) & ((1 << count) - 1)) != 0;
			}

			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static bool IsAnyNeon(ushort tag, ushort* tags, int count)
		{
			if (Arm.Neon.IsNeonSupported)
			{
				var wanted = Arm.Neon.vdupq_n_u16(tag);
				var equal = Arm.Neon.vmovn_high_u16(Arm.Neon.vmovn_u16(Arm.Neon.vceqq_u16(wanted, Arm.Neon.vld1q_u16(tags))),
					Arm.Neon.vceqq_u16(wanted, Arm.Neon.vld1q_u16(tags + 8)));

				return NeonMasks.FirstSet(equal) < count;
			}

			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static bool IsAnyScalar(ushort tag, ushort* tags, int count)
		{
			var isAny = 0;

			for (var i = 0; i < WindowTags; i++)
				isAny |= math.select(0, 1, (tags[i] == tag) & (i < count));

			return isAny != 0;
		}
	}
}
