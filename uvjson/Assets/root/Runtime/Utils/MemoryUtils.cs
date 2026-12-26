using System.Runtime.CompilerServices;
using Unity.Burst.Intrinsics;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Json.Schema.Utils
{
	// This class exists only because package does not want to have
	// a hard dependency on System.Buffers.Binary
	internal static unsafe class MemoryUtils
	{
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static ushort Load16(void* ptr)
		{
			ushort v;
			UnsafeUtility.MemCpy(&v, ptr, sizeof(ushort));
			return v;
		}
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static uint Load32(void* ptr)
		{
			uint v;
			UnsafeUtility.MemCpy(&v, ptr, sizeof(uint));
			return v;
		}
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static ulong Load64(void* ptr)
		{
			ulong v;
			UnsafeUtility.MemCpy(&v, ptr, sizeof(ulong));
			return v;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static v128 Load128(void* ptr)
		{
			v128 v;
			UnsafeUtility.MemCpy(&v, ptr, sizeof(v128));
			return v;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static v256 Load256(void* ptr)
		{
			v256 v;
			UnsafeUtility.MemCpy(&v, ptr, sizeof(v256));
			return v;
		}
		
		/// <summary>
		/// Converts big-endian 64-bit word into a little-endian and vice versa.
		/// Compiles down to a single instruction on X86 (bswap) and NEON (rev).
		/// Potentially can be replaced with System.Buffers.Binary.BinaryPrimitives.ReverseEndianness()
		/// call that would produce exactly the same assembly, but would require an imported .dll
		/// (manually or via NuGet for Unity).
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static ulong ReverseEndianness(ulong v)
		{
			v = (v << 8 & 0xFF00FF00FF00FF00UL) | (v >> 8 & 0x00FF00FF00FF00FFUL);
			v = (v << 16 & 0xFFFF0000FFFF0000UL) | (v >> 16 & 0x0000FFFF0000FFFFUL);
			return (v << 32) | (v >> 32);
		}
	}
}