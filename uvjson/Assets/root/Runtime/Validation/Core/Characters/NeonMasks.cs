using System.Runtime.CompilerServices;
using Unity.Burst.Intrinsics;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Validation.Core.Characters
{
	/// <summary>
	/// NEON has no movemask. These turn vectors of 0x00 / 0xFF lanes into bitmasks (bit i: lane i): each lane is weighted
	/// by its bit, then neighbouring lanes are added pairwise until eight of them are one mask byte.
	/// </summary>
	/// <remarks>
	/// Guarded by IsNeonSupported alone. IsNeonArmv82FeaturesSupported means the Armv8.2 extensions (dot product, crypto,
	/// RDMA), which a plain ARMv8 Android build lacks. Burst reports NEON on AArch64 only, so AArch64 instructions are
	/// fine here; ARMv7 runs the scalar paths. Every helper repeats its guard (BC1200, see
	/// <see cref="Utf8CharacterClassifier"/>).
	/// </remarks>
	internal static class NeonMasks
	{
		private const ulong LaneBits = 0x8040_2010_0804_0201;

		/// <summary>64 lanes.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static ulong Of(v128 b0, v128 b1, v128 b2, v128 b3)
		{
			if (Arm.Neon.IsNeonSupported == false)
				return 0;

			var weights = new v128(LaneBits, LaneBits);

			var low = Arm.Neon.vpaddq_u8(Arm.Neon.vandq_u8(b0, weights), Arm.Neon.vandq_u8(b1, weights));
			var high = Arm.Neon.vpaddq_u8(Arm.Neon.vandq_u8(b2, weights), Arm.Neon.vandq_u8(b3, weights));
			var sums = Arm.Neon.vpaddq_u8(low, high);

			return Arm.Neon.vpaddq_u8(sums, sums).ULong0;
		}

		/// <summary>32 lanes.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static uint Of(v128 b0, v128 b1)
		{
			if (Arm.Neon.IsNeonSupported == false)
				return 0;

			var weights = new v128(LaneBits, LaneBits);
			var sums = Arm.Neon.vpaddq_u8(Arm.Neon.vandq_u8(b0, weights), Arm.Neon.vandq_u8(b1, weights));
			sums = Arm.Neon.vpaddq_u8(sums, sums);

			return Arm.Neon.vpaddq_u8(sums, sums).UInt0;
		}

		/// <summary>Any of the 64 bytes is 0x80 or above.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool AnyHigh(v128 b0, v128 b1, v128 b2, v128 b3) =>
			Arm.Neon.IsNeonSupported &&
			Arm.Neon.vmaxvq_u8(Arm.Neon.vorrq_u8(Arm.Neon.vorrq_u8(b0, b1), Arm.Neon.vorrq_u8(b2, b3))) >= 0x80;

		/// <summary>Sixteen 16-bit units as bytes, those above 0xFF as 0xFF.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static v128 Narrow(v128 low, v128 high) =>
			Arm.Neon.IsNeonSupported ? Arm.Neon.vqmovn_high_u16(Arm.Neon.vqmovn_u16(low), high) : default;

		/// <summary>0xFF for each of sixteen 16-bit units whose top six bits are <paramref name="tag"/>: 0x36 for the
		/// high surrogates, 0x37 for the low ones.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static v128 HaveTopBits(v128 low, v128 high, ushort tag)
		{
			if (Arm.Neon.IsNeonSupported == false)
				return default;

			var tags = Arm.Neon.vdupq_n_u16(tag);

			return Arm.Neon.vmovn_high_u16(
				Arm.Neon.vmovn_u16(Arm.Neon.vceqq_u16(Arm.Neon.vshrq_n_u16(low, 10), tags)),
				Arm.Neon.vceqq_u16(Arm.Neon.vshrq_n_u16(high, 10), tags));
		}

		/// <summary>The first lane that is set, of 16 that are 0 or 0xFF; 16 if none is.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int FirstSet(v128 lanes)
		{
			// 4 bits per lane
			return Arm.Neon.IsNeonSupported ? math.tzcnt(Arm.Neon.vshrn_n_u16(lanes, 4).ULong0) >> 2 : 16;
		}
	}
}
