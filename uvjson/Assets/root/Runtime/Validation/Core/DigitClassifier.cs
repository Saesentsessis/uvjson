using System.Runtime.CompilerServices;
using Unity.Burst.Intrinsics;

namespace Saesentsessis.Json.Schema.Validation.Core
{
	/// <summary>
	/// The digits ('0'-'9') among the <see cref="WindowUnits"/> units at a pointer, as a bitmask (bit i: unit i is a
	/// digit), for the number scan in <see cref="JsonScanner{TUnits}"/>. x86 only: AVX2, else SSE2; callers check
	/// <c>X86.Sse2.IsSse2Supported</c> first. The per-instruction-set methods return false where their instructions
	/// are unavailable; the tests call each one directly.
	/// </summary>
	/// <remarks>
	/// The compares are Int64Parser's: bytes + 0x50 below -118 (signed) are 0x30-0x39, and 16-bit units + 0x7FD0
	/// below -32758 are too. UTF-16 compares the 16-bit units, then packs the results to bytes for the movemask.
	/// </remarks>
	internal static unsafe class DigitClassifier
	{
		/// <summary>Units the mask covers; all of them must be readable.</summary>
		public const int WindowUnits = 32;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static uint Utf8(byte* units)
		{
			if (X86.Avx2.IsAvx2Supported)
			{
				Utf8Avx2(units, out var mask);
				return mask;
			}

			if (X86.Sse2.IsSse2Supported)
			{
				Utf8Sse2(units, out var mask);
				return mask;
			}

			return 0;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static uint Utf16(ushort* units)
		{
			if (X86.Avx2.IsAvx2Supported)
			{
				Utf16Avx2(units, out var mask);
				return mask;
			}

			if (X86.Sse2.IsSse2Supported)
			{
				Utf16Sse2(units, out var mask);
				return mask;
			}

			return 0;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool Utf8Avx2(byte* units, out uint mask)
		{
			if (X86.Avx2.IsAvx2Supported)
			{
				var shifted = X86.Avx2.mm256_add_epi8(X86.Avx.mm256_loadu_si256(units), X86.Avx.mm256_set1_epi8(0x50));
				mask = (uint)X86.Avx2.mm256_movemask_epi8(X86.Avx2.mm256_cmpgt_epi8(X86.Avx.mm256_set1_epi8(0x8A), shifted));
				return true;
			}

			mask = 0;
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool Utf8Sse2(byte* units, out uint mask)
		{
			if (X86.Sse2.IsSse2Supported)
			{
				var add = X86.Sse2.set1_epi8(0x50);
				var limit = X86.Sse2.set1_epi8(-118);

				var low = X86.Sse2.cmpgt_epi8(limit, X86.Sse2.add_epi8(X86.Sse2.loadu_si128(units), add));
				var high = X86.Sse2.cmpgt_epi8(limit, X86.Sse2.add_epi8(X86.Sse2.loadu_si128(units + 16), add));

				mask = (uint)X86.Sse2.movemask_epi8(low) | ((uint)X86.Sse2.movemask_epi8(high) << 16);
				return true;
			}

			mask = 0;
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool Utf16Avx2(ushort* units, out uint mask)
		{
			if (X86.Avx2.IsAvx2Supported)
			{
				var add = X86.Avx.mm256_set1_epi16(0x7FD0);
				var limit = X86.Avx.mm256_set1_epi16(-32758);

				var low = X86.Avx2.mm256_cmpgt_epi16(limit, X86.Avx2.mm256_add_epi16(X86.Avx.mm256_loadu_si256(units), add));
				var high = X86.Avx2.mm256_cmpgt_epi16(limit,
					X86.Avx2.mm256_add_epi16(X86.Avx.mm256_loadu_si256(units + 16), add));

				// packs works per 128-bit lane (low 0-7, high 0-7, low 8-15, high 8-15): the permute restores the order
				var packed = X86.Avx2.mm256_permute4x64_epi64(X86.Avx2.mm256_packs_epi16(low, high), 0xD8);
				mask = (uint)X86.Avx2.mm256_movemask_epi8(packed);
				return true;
			}

			mask = 0;
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool Utf16Sse2(ushort* units, out uint mask)
		{
			if (X86.Sse2.IsSse2Supported)
			{
				var add = X86.Sse2.set1_epi16(0x7FD0);
				var limit = X86.Sse2.set1_epi16(-32758);

				var d0 = X86.Sse2.cmpgt_epi16(limit, X86.Sse2.add_epi16(X86.Sse2.loadu_si128(units), add));
				var d1 = X86.Sse2.cmpgt_epi16(limit, X86.Sse2.add_epi16(X86.Sse2.loadu_si128(units + 8), add));
				var d2 = X86.Sse2.cmpgt_epi16(limit, X86.Sse2.add_epi16(X86.Sse2.loadu_si128(units + 16), add));
				var d3 = X86.Sse2.cmpgt_epi16(limit, X86.Sse2.add_epi16(X86.Sse2.loadu_si128(units + 24), add));

				mask = (uint)X86.Sse2.movemask_epi8(X86.Sse2.packs_epi16(d0, d1)) |
				       ((uint)X86.Sse2.movemask_epi8(X86.Sse2.packs_epi16(d2, d3)) << 16);
				return true;
			}

			mask = 0;
			return false;
		}
	}
}
