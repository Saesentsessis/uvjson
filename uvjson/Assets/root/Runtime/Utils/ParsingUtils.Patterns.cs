using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Utils
{
	internal static partial class ParsingUtils
	{
		[BurstCompile(DisableSafetyChecks = true, CompileSynchronously = true)]
		public static unsafe void FindSymbolIndices(byte* ptr, int byteLength, int* outIndices, int indicesCapacity,
			byte symbol, out int indicesWritten)
		{
			if (X86.Avx2.IsAvx2Supported)
				FindSymbolIndices_Avx2(ptr, byteLength, outIndices, indicesCapacity, symbol, out indicesWritten);
			else if (X86.Sse2.IsSse2Supported)
				FindSymbolIndices_Sse2(ptr, byteLength, outIndices, indicesCapacity, symbol, out indicesWritten);
			else if (Arm.Neon.IsNeonSupported & Arm.Neon.IsNeonArmv82FeaturesSupported)
				FindSymbolIndices_Neon(ptr, byteLength, outIndices, indicesCapacity, symbol, out indicesWritten);
			else
				FindSymbolIndices_SWAR(ptr, byteLength, outIndices, indicesCapacity, symbol, out indicesWritten);
		}

		[BurstCompile(DisableSafetyChecks = true, CompileSynchronously = true)]
		public static unsafe void FindSymbolIndices(ushort* ptr, int charLength, int* outIndices, int indicesCapacity,
			ushort symbol, out int indicesWritten)
		{
			if (X86.Avx2.IsAvx2Supported)
				FindSymbolIndices_Avx2(ptr, charLength, outIndices, indicesCapacity, symbol, out indicesWritten);
			else if (X86.Sse2.IsSse2Supported)
				FindSymbolIndices_Sse2(ptr, charLength, outIndices, indicesCapacity, symbol, out indicesWritten);
			else if (Arm.Neon.IsNeonSupported & Arm.Neon.IsNeonArmv82FeaturesSupported)
				FindSymbolIndices_Neon(ptr, charLength, outIndices, indicesCapacity, symbol, out indicesWritten);
			else
				FindSymbolIndices_SWAR(ptr, charLength, outIndices, indicesCapacity, symbol, out indicesWritten);
		}

		#region Avx2
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static unsafe void FindSymbolIndices_Avx2(byte* ptr, int byteLength, int* outIndices,
			int indicesCapacity, byte symbol, out int indicesWritten)
		{
			const int bytesPerBlock = 64;
			const int halfBytesPerBlock = bytesPerBlock / 2;

			if (byteLength <= 0 || indicesCapacity <= 0)
			{
				indicesWritten = 0;
				return;
			}
			
			if (X86.Avx2.IsAvx2Supported)
			{
				var blockCount = byteLength / bytesPerBlock;
				var endPtr = ptr + blockCount * bytesPerBlock;
				var remainingBytes = byteLength - blockCount * bytesPerBlock - halfBytesPerBlock;

				var symbolMask = new v256(symbol);
				var baseIdx = 0;
				var count = 0;

				while (ptr < endPtr && count <= indicesCapacity - bytesPerBlock)
				{
					var mask0 = MatchBlock32(ptr, symbolMask);
					var mask1 = MatchBlock32(ptr + halfBytesPerBlock, symbolMask);

					while (mask0 != 0)
					{
						var bitIndex = math.tzcnt(mask0);
						outIndices[count++] = baseIdx + bitIndex;
						mask0 &= mask0 - 1;
					}

					while (mask1 != 0)
					{
						var bitIndex = math.tzcnt(mask1);
						outIndices[count++] = baseIdx + bitIndex + halfBytesPerBlock;
						mask1 &= mask1 - 1;
					}

					baseIdx += bytesPerBlock;
					ptr += bytesPerBlock;
				}

				if (ptr < endPtr)
				{
					var mask = MatchBlock32(ptr, symbolMask);
					
					while (mask != 0 && count < indicesCapacity)
					{
						var bitIndex = math.tzcnt(mask);
						outIndices[count++] = baseIdx + bitIndex;
						mask &= mask - 1;
					}

					baseIdx += halfBytesPerBlock;
					ptr += halfBytesPerBlock;
				}

				if (remainingBytes > 0 && count < indicesCapacity)
				{
					var tailStackPtr = stackalloc byte[halfBytesPerBlock];
					UnsafeUtility.MemClear(tailStackPtr, halfBytesPerBlock);
					UnsafeUtility.MemCpy(tailStackPtr, ptr, remainingBytes);
					
					var mask = MatchBlock32(tailStackPtr, symbolMask);

					var validElements = remainingBytes >> 1;
					mask &= (1U << validElements) - 1;
					
					while (mask != 0 && count < indicesCapacity)
					{
						var bitIndex = math.tzcnt(mask);
						outIndices[count++] = baseIdx + bitIndex;
						mask &= mask - 1;
					}
				}

				indicesWritten = count;
				return;
			}
			
			FindSymbolIndices_SWAR(ptr, byteLength, outIndices, indicesCapacity, symbol, out indicesWritten);
			return;

			// Guarded itself (BC1200 on targets without AVX2 otherwise: Burst checks a helper before inlining it)
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			static uint MatchBlock32(byte* p, v256 symbolMask)
			{
				if (X86.Avx2.IsAvx2Supported)
				{
					var cmp = X86.Avx2.mm256_cmpeq_epi8(MemoryUtils.Load256(p), symbolMask);
				
					return (uint)X86.Avx2.mm256_movemask_epi8(cmp);
				}

				return 0;
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static unsafe void FindSymbolIndices_Avx2(ushort* ptr, int charLength, int* outIndices,
			int indicesCapacity, ushort symbol, out int indicesWritten)
		{
			const int bytesPerBlock = 64;
			const int elementsPerBlock = bytesPerBlock / sizeof(ushort);

			if (charLength <= 0 || indicesCapacity <= 0)
			{
				indicesWritten = 0;
				return;
			}
			
			if (X86.Avx2.IsAvx2Supported)
			{
				var bytePtr = (byte*)ptr;
				var byteLength = sizeof(ushort) * charLength;
				var blockCount = byteLength / bytesPerBlock;
				var endBytePtr = bytePtr + blockCount * bytesPerBlock;
				var remainingBytes = byteLength - blockCount * bytesPerBlock;

				var symbolMask = new v256(symbol);
				var baseIdx = 0;
				var count = 0;
				
				while (bytePtr < endBytePtr && count <= indicesCapacity - elementsPerBlock)
				{
					var mask = MatchBlock32(bytePtr, symbolMask);

					while (mask != 0)
					{
						var bitIndex = math.tzcnt(mask);
						outIndices[count++] = baseIdx + bitIndex;
						mask &= mask - 1;
					}

					baseIdx += elementsPerBlock;
					bytePtr += bytesPerBlock;
				}

				while (bytePtr < endBytePtr)
				{
					var mask = MatchBlock32(bytePtr, symbolMask);

					while (mask != 0 && count < indicesCapacity)
					{
						var bitIndex = math.tzcnt(mask);
						outIndices[count++] = baseIdx + bitIndex;
						mask &= mask - 1;
					}
					
					baseIdx += elementsPerBlock;
					bytePtr += bytesPerBlock;
				}

				if (remainingBytes > 0 && count < indicesCapacity)
				{
					var tailStackPtr = stackalloc byte[bytesPerBlock];
					UnsafeUtility.MemClear(tailStackPtr, bytesPerBlock);
					UnsafeUtility.MemCpy(tailStackPtr, bytePtr, remainingBytes);
					
					var mask = MatchBlock32(tailStackPtr, symbolMask);
					
					var validElements = remainingBytes >> 1;
					mask &= (1U << validElements) - 1;

					while (mask != 0 && count < indicesCapacity)
					{
						var bitIndex = math.tzcnt(mask);
						outIndices[count++] = baseIdx + bitIndex;
						mask &= mask - 1;
					}
				}
				
				indicesWritten = count;
				return;
			}
			
			FindSymbolIndices_SWAR(ptr, charLength, outIndices, indicesCapacity, symbol, out indicesWritten);
			
			// Guarded itself (BC1200 on targets without AVX2 otherwise: Burst checks a helper before inlining it)
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			static uint MatchBlock32(byte* p, v256 symbolMask)
			{
				if (X86.Avx2.IsAvx2Supported)
				{
					var cmp0 = X86.Avx2.mm256_cmpeq_epi16(MemoryUtils.Load256(p), symbolMask); // elements 0..15
					var cmp1 = X86.Avx2.mm256_cmpeq_epi16(MemoryUtils.Load256(p + 32), symbolMask); // elements 16..31

					// packs works per 128-bit lane (byte order 0..7, 16..23, 8..15, 24..31); 0xD8 restores element order.
					var packed = X86.Avx2.mm256_packs_epi16(cmp0, cmp1);
					packed = X86.Avx2.mm256_permute4x64_epi64(packed, 0xD8);

					return (uint)X86.Avx2.mm256_movemask_epi8(packed);
				}

				return 0;
			}
		}

		#endregion

		#region Sse2
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static unsafe void FindSymbolIndices_Sse2(byte* ptr, int byteLength, int* outIndices,
			int indicesCapacity, byte symbol, out int indicesWritten)
		{
			const int bytesPerBlock = 32;
			
			if (X86.Sse2.IsSse2Supported)
			{
				var blockCount = byteLength / bytesPerBlock;
				var endPtr = ptr + blockCount * bytesPerBlock;
				var remainingBytes = byteLength - blockCount * bytesPerBlock;

				var symbolMask = new v128(symbol);
				var baseIdx = 0;
				var count = 0;

				while (ptr < endPtr && count < indicesCapacity - bytesPerBlock)
				{
					var cmp = X86.Sse2.cmpeq_epi8(*(v128*)ptr, symbolMask);
					var mask = (uint)X86.Sse2.movemask_epi8(cmp);

					while (mask != 0)
					{
						var bitIndex = math.tzcnt(mask);
						outIndices[count++] = baseIdx + bitIndex;
						mask &= mask - 1;
					}

					baseIdx += bytesPerBlock;
					ptr += bytesPerBlock;
				}

				if (remainingBytes > 0 && count < indicesCapacity)
				{
					var lastBlockStackPtr = stackalloc byte[bytesPerBlock];
					UnsafeUtility.MemClear(lastBlockStackPtr, bytesPerBlock);
					UnsafeUtility.MemCpy(lastBlockStackPtr, ptr, remainingBytes);

					var cmp = X86.Sse2.cmpeq_epi8(*(v128*)ptr, symbolMask);
					var mask = (uint)X86.Sse2.movemask_epi8(cmp);
					
					var validElements = remainingBytes >> 1;
					mask &= (1U << validElements) - 1;

					while (mask != 0 && count < indicesCapacity)
					{
						var bitIndex = math.tzcnt(mask);
						outIndices[count++] = baseIdx + bitIndex;
						mask &= mask - 1;
					}
				}

				indicesWritten = count;
			}
			
			FindSymbolIndices_SWAR(ptr, byteLength, outIndices, indicesCapacity, symbol, out indicesWritten);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static unsafe void FindSymbolIndices_Sse2(ushort* ptr, int byteLength, int* outIndices,
			int indicesCapacity, ushort symbol, out int indicesWritten)
		{
			const int bytesPerBlock = 32;
			const int elementsPerBlock = bytesPerBlock / sizeof(ushort);
			
			if (X86.Sse2.IsSse2Supported)
			{
				var bytePtr = (byte*)ptr;
				var blockCount = byteLength / bytesPerBlock;
				var endBytePtr = bytePtr + blockCount * bytesPerBlock;
				var remainingBytes = byteLength - blockCount * bytesPerBlock;

				var symbolMask = new v128(symbol);
				var baseIdx = 0;
				var count = 0;

				while (bytePtr <= endBytePtr && count < indicesCapacity - elementsPerBlock)
				{
					var cmp0 = X86.Sse2.cmpeq_epi16(*(v128*)bytePtr, symbolMask);
					var cmp1 = X86.Sse2.cmpeq_epi16(*(v128*)(bytePtr + elementsPerBlock), symbolMask);
					
					var cmp = X86.Sse2.packs_epi16(cmp0, cmp1);
					var mask = (uint)X86.Sse2.movemask_epi8(cmp);

					while (mask != 0)
					{
						var bitIndex = math.tzcnt(mask);
						outIndices[count++] = baseIdx + bitIndex;
						mask &= mask - 1;
					}

					baseIdx += elementsPerBlock;
					bytePtr += bytesPerBlock;
				}
				
				if (remainingBytes > 0 && count < indicesCapacity)
				{
					var tailStackPtr = stackalloc byte[bytesPerBlock];
					UnsafeUtility.MemClear(tailStackPtr, bytesPerBlock);
					UnsafeUtility.MemCpy(tailStackPtr, bytePtr, remainingBytes);
					
					var cmp0 = X86.Sse2.cmpeq_epi16(*(v128*)bytePtr, symbolMask);
					var cmp1 = X86.Sse2.cmpeq_epi16(*(v128*)(bytePtr + elementsPerBlock), symbolMask);
					
					var cmp = X86.Sse2.packs_epi16(cmp0, cmp1);
					var mask = (uint)X86.Sse2.movemask_epi8(cmp);

					var validElements = remainingBytes >> 1;
					mask &= (1U << validElements) - 1;
					
					while (mask != 0 && count < indicesCapacity)
					{
						var bitIndex = math.tzcnt(mask);
						outIndices[count++] = baseIdx + bitIndex;
						mask &= mask - 1;
					}
				}
				
				indicesWritten = count;
			}
			
			FindSymbolIndices_SWAR(ptr, byteLength, outIndices, indicesCapacity, symbol, out indicesWritten);
		}

		#endregion

		#region NEON
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static unsafe void FindSymbolIndices_Neon(byte* ptr, int byteLength, int* outIndices,
			int indicesCapacity, byte symbol, out int indicesWritten)
		{
			const int bytesPerBlock = 16;
			
			// Two checks: in a debug build Burst doesn't recognise them joined by &&, and compiles this for every CPU
			if (Arm.Neon.IsNeonSupported)
			if (Arm.Neon.IsNeonArmv82FeaturesSupported)
			{
				var blockCount = byteLength / bytesPerBlock;
				var endPtr = ptr + blockCount * bytesPerBlock;
				var remainingBytes = byteLength - blockCount * bytesPerBlock;

				var symbolMask = new v128(symbol);
				var baseIdx = 0;
				var count = 0;

				while (ptr < endPtr && count <= indicesCapacity - bytesPerBlock)
				{
					var cmp = Arm.Neon.vceqq_u8(*(v128*)ptr, symbolMask);
					var mask = MoveMask_Neon(cmp);

					while (mask != 0)
					{
						var bitIndex = math.tzcnt(mask);
						outIndices[count++] = baseIdx + bitIndex;
						mask &= mask - 1;
					}

					baseIdx += bytesPerBlock;
					ptr += bytesPerBlock;
				}

				if (remainingBytes > 0 && count < indicesCapacity)
				{
					var lastBlockStackPtr = stackalloc byte[bytesPerBlock];
					UnsafeUtility.MemClear(lastBlockStackPtr, bytesPerBlock);
					UnsafeUtility.MemCpy(lastBlockStackPtr, ptr, remainingBytes);

					var cmp = Arm.Neon.vceqq_u8(*(v128*)ptr, symbolMask);
					var mask = MoveMask_Neon(cmp);
					
					var validElements = remainingBytes >> 1;
					mask &= (1U << validElements) - 1;

					while (mask != 0 && count < indicesCapacity)
					{
						var bitIndex = math.tzcnt(mask);
						outIndices[count++] = baseIdx + bitIndex;
						mask &= mask - 1;
					}
				}

				indicesWritten = count;
			}
			
			FindSymbolIndices_SWAR(ptr, byteLength, outIndices, indicesCapacity, symbol, out indicesWritten);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static unsafe void FindSymbolIndices_Neon(ushort* ptr, int byteLength, int* outIndices,
			int indicesCapacity, ushort symbol, out int indicesWritten)
		{
			const int bytesPerBlock = 16;
			const int elementsPerBlock = bytesPerBlock / sizeof(ushort);
			
			if (Arm.Neon.IsNeonSupported)
			if (Arm.Neon.IsNeonArmv82FeaturesSupported)
			{
				var bytePtr = (byte*)ptr;
				var blockCount = byteLength / bytesPerBlock;
				var endPtr = bytePtr + blockCount * bytesPerBlock;
				var remainingBytes = byteLength - blockCount * bytesPerBlock;

				var symbolMask = new v128(symbol);
				var baseIdx = 0;
				var count = 0;

				while (ptr < endPtr && count <= indicesCapacity - elementsPerBlock)
				{
					var cmp0 = Arm.Neon.vceqq_u16(*(v128*)bytePtr, symbolMask);
					var cmp1 = Arm.Neon.vceqq_u16(*(v128*)(bytePtr + elementsPerBlock), symbolMask);

					var cmp0U8 = Arm.Neon.vqmovn_u16(cmp0);
					var cmp1U8 = Arm.Neon.vqmovn_u16(cmp1);
					
					var cmp = Arm.Neon.vcombine_u16(cmp0U8, cmp1U8);
					var mask = MoveMask_Neon(cmp);
					
					while (mask != 0)
					{
						var bitIndex = math.tzcnt(mask);
						outIndices[count++] = baseIdx + bitIndex;
						mask &= mask - 1;
					}

					baseIdx += elementsPerBlock;
					bytePtr += bytesPerBlock;
				}
				
				if (remainingBytes > 0 && count < indicesCapacity)
				{
					var lastBlockStackPtr = stackalloc byte[bytesPerBlock];
					UnsafeUtility.MemClear(lastBlockStackPtr, bytesPerBlock);
					UnsafeUtility.MemCpy(lastBlockStackPtr, bytePtr, remainingBytes);

					var cmp0 = Arm.Neon.vceqq_u16(*(v128*)bytePtr, symbolMask);
					var cmp1 = Arm.Neon.vceqq_u16(*(v128*)(bytePtr + elementsPerBlock), symbolMask);

					var cmp0U8 = Arm.Neon.vqmovn_u16(cmp0);
					var cmp1U8 = Arm.Neon.vqmovn_u16(cmp1);
					
					var cmp = Arm.Neon.vcombine_u16(cmp0U8, cmp1U8);
					var mask = MoveMask_Neon(cmp);
					
					var validElements = remainingBytes >> 1;
					mask &= (1U << validElements) - 1;

					while (mask != 0 && count < indicesCapacity)
					{
						var bitIndex = math.tzcnt(mask);
						outIndices[count++] = baseIdx + bitIndex;
						mask &= mask - 1;
					}
				}

				indicesWritten = count;
			}
			
			FindSymbolIndices_SWAR(ptr, byteLength, outIndices, indicesCapacity, symbol, out indicesWritten);
		}
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static uint MoveMask_Neon(v128 cmp)
		{
			if (Arm.Neon.IsNeonSupported)
			if (Arm.Neon.IsNeonArmv82FeaturesSupported)
			{
				// Emulates pmovmskb for ARM NEON by extracting high bits of each byte into a 16-bit integer mask.
				var low = Arm.Neon.vgetq_lane_u64(cmp, 0);
				var high = Arm.Neon.vgetq_lane_u64(cmp, 1);

				// Isolate bit 7 of each byte and compact using multiplication constants
				var m0 = (low & 0x8080808080808080UL) >> 7;
				var loBits = (uint)((m0 * 0x00204081UL) >> 32); // Compact 8 bits into lower byte

				var m1 = (high & 0x8080808080808080UL) >> 7;
				var hiBits = (uint)((m1 * 0x00204081UL) >> 32);

				return loBits | (hiBits << 8);
			}

			return 0U;
		}

		#endregion

		#region SWAR fallback
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static unsafe void FindSymbolIndices_SWAR(byte* ptr, int byteLength, int* outIndices,
			int indicesCapacity, byte symbol, out int indicesWritten)
		{
			const ulong lowMask = 0x7F_7F_7F_7F_7F_7F_7F_7FUL;
			const ulong highMask = 0x80_80_80_80_80_80_80_80UL;
			const ulong gatherMask = 0x0002040810204081UL;

			var pattern = symbol * 0x0101010101010101UL;
			var blockEnd = byteLength & ~31;
			var safeCapacity = indicesCapacity - 32; // an unconditional flatten may touch 32 slots
			var count = 0;
			var pos = 0;

			for (; pos < blockEnd && count <= safeCapacity; pos += 32)
			{
				var mask = MatchMask32(ptr + pos, pattern);
				if (mask != 0)
					count += FlattenUnconditional(mask, pos, outIndices + count);
			}

			for (; pos < blockEnd; pos += 32) // buffer nearly full: bounded extraction
			{
				if (FlattenBounded(MatchMask32(ptr + pos, pattern), pos, outIndices, ref count, indicesCapacity) == false)
					goto Done;
			}

			if (pos < byteLength)
			{
				if (byteLength >= 32)
				{
					// Overlapping last block; clear the lanes that were already handled.
					var shift = 32 - (byteLength - pos); // 1..31
					var mask = (MatchMask32(ptr + byteLength - 32, pattern) >> shift) << shift;
					FlattenBounded(mask, byteLength - 32, outIndices, ref count, indicesCapacity);
				}
				else
				{
					for (; pos < byteLength; pos++)
					{
						if (ptr[pos] != symbol) continue;
						if (count == indicesCapacity) break;
						outIndices[count++] = pos;
					}
				}
			}

			Done:
			indicesWritten = count;
			return;

			// Bit 7 of each byte set <=> that byte is non-zero. Exact: no carries cross byte boundaries.
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			static ulong NonZeroBytes(ulong v) => (((v & lowMask) + lowMask) | v) & highMask;
			
			// Bit i set <=> byte i of the 32-byte block equals the symbol.
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			static uint MatchMask32(byte* p, ulong pattern)
			{
				var n0 = NonZeroBytes(MemoryUtils.Load64(p) ^ pattern);
				var n1 = NonZeroBytes(MemoryUtils.Load64(p + 8) ^ pattern);
				var n2 = NonZeroBytes(MemoryUtils.Load64(p + 16) ^ pattern);
				var n3 = NonZeroBytes(MemoryUtils.Load64(p + 24) ^ pattern);

				if ((n0 & n1 & n2 & n3) == highMask)
					return 0; // no byte matched

				var nonMatch = (uint)((n0 * gatherMask) >> 56)
				               | ((uint)((n1 * gatherMask) >> 56) << 8)
				               | ((uint)((n2 * gatherMask) >> 56) << 16)
				               | ((uint)((n3 * gatherMask) >> 56) << 24);

				return ~nonMatch;
			}
			
			// Needs 32 writable slots at dst. tzcnt(0) == 32, so surplus slots hold garbage that later writes overwrite.
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			static int FlattenUnconditional(uint mask, int baseIdx, int* dst)
			{
				var n = math.countbits(mask);

				for (var k = 0; k < 8; k++) { dst[k] = baseIdx + math.tzcnt(mask); mask &= mask - 1; }

				if (n > 8)
				{
					for (var k = 8; k < 16; k++) { dst[k] = baseIdx + math.tzcnt(mask); mask &= mask - 1; }

					if (n > 16)
					{
						for (var k = 16; k < 24; k++) { dst[k] = baseIdx + math.tzcnt(mask); mask &= mask - 1; }

						if (n > 24)
							for (var k = 24; k < 32; k++) { dst[k] = baseIdx + math.tzcnt(mask); mask &= mask - 1; }
					}
				}

				return n;
			}
			
			// Returns false once the buffer is full, so the caller can stop scanning.
			static bool FlattenBounded(uint mask, int baseIdx, int* dst, ref int count, int capacity)
			{
				while (mask != 0)
				{
					if (count == capacity) return false;
					dst[count++] = baseIdx + math.tzcnt(mask);
					mask &= mask - 1;
				}

				return count < capacity;
			}
		}
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static unsafe void FindSymbolIndices_SWAR(ushort* ptr, int charLength, int* outIndices,
			int indicesCapacity, ushort symbol, out int indicesWritten)
		{
			const ulong lowMask = 0x7FFF_7FFF_7FFF_7FFFUL;
			const ulong highMask = 0x8000_8000_8000_8000UL;
			const ulong gatherMask = 0x0000_2000_4000_8001UL;

			if (charLength <= 0 || indicesCapacity <= 0)
			{
				indicesWritten = 0;
				return;
			}
			
			var pattern = symbol * 0x0001_0001_0001_0001UL;
			var byteLength = charLength * sizeof(ushort);
			var blockEnd = charLength & ~31; // blocks of 32 elements (64 bytes)
			var safeCapacity = indicesCapacity - 32; // an unconditional flatten may touch 32 slots
			var count = 0;
			var pos = 0;
			
			for (; pos < blockEnd && count <= safeCapacity; pos += 32)
			{
				var mask = MatchMask32(ptr + pos, pattern);
				if (mask != 0)
					count += FlattenUnconditional(mask, pos, outIndices + count);
			}

			for (; pos < blockEnd; pos += 32) // buffer nearly full: bounded extraction
			{
				if (FlattenBounded(MatchMask32(ptr + pos, pattern), pos, outIndices, ref count, indicesCapacity) == false)
					goto Done;
			}

			if (pos < charLength)
			{
				if (charLength >= 32)
				{
					// Overlapping last block; clear the lanes that were already handled.
					var shift = 32 - (charLength - pos); // 1..31
					var mask = (MatchMask32(ptr + charLength - 32, pattern) >> shift) << shift;
					FlattenBounded(mask, charLength - 32, outIndices, ref count, indicesCapacity);
				}
				else
				{
					for (; pos < charLength; pos++)
					{
						if (ptr[pos] != symbol) continue;
						if (count == indicesCapacity) break;
						outIndices[count++] = pos;
					}
				}
			}

			Done:
			indicesWritten = count;
			return;

			// Bit 15 of each 16-bit lane set <=> that lane is non-zero. Exact: no carries cross lane boundaries.
		    [MethodImpl(MethodImplOptions.AggressiveInlining)]
		    static ulong NonZeroLanes(ulong v) => (((v & lowMask) + lowMask) | v) & highMask;

		    // Bit i set <=> element i of the 32-element block equals the symbol.
		    [MethodImpl(MethodImplOptions.AggressiveInlining)]
		    static uint MatchMask32(ushort* p, ulong pattern)
		    {
		       var n0 = NonZeroLanes(MemoryUtils.Load64(p) ^ pattern);
		       var n1 = NonZeroLanes(MemoryUtils.Load64(p + 4) ^ pattern);
		       var n2 = NonZeroLanes(MemoryUtils.Load64(p + 8) ^ pattern);
		       var n3 = NonZeroLanes(MemoryUtils.Load64(p + 12) ^ pattern);
		       var n4 = NonZeroLanes(MemoryUtils.Load64(p + 16) ^ pattern);
		       var n5 = NonZeroLanes(MemoryUtils.Load64(p + 20) ^ pattern);
		       var n6 = NonZeroLanes(MemoryUtils.Load64(p + 24) ^ pattern);
		       var n7 = NonZeroLanes(MemoryUtils.Load64(p + 28) ^ pattern);

		       if ((n0 & n1 & n2 & n3 & n4 & n5 & n6 & n7) == highMask)
		          return 0; // no element matched

		       var nonMatch = (uint)((n0 * gatherMask) >> 60)
		                      | ((uint)((n1 * gatherMask) >> 60) << 4)
		                      | ((uint)((n2 * gatherMask) >> 60) << 8)
		                      | ((uint)((n3 * gatherMask) >> 60) << 12)
		                      | ((uint)((n4 * gatherMask) >> 60) << 16)
		                      | ((uint)((n5 * gatherMask) >> 60) << 20)
		                      | ((uint)((n6 * gatherMask) >> 60) << 24)
		                      | ((uint)((n7 * gatherMask) >> 60) << 28);

		       return ~nonMatch;
		    }

		    // Needs 32 writable slots at dst. tzcnt(0) == 32, so surplus slots hold garbage that later writes overwrite.
		    [MethodImpl(MethodImplOptions.AggressiveInlining)]
		    static int FlattenUnconditional(uint mask, int baseIdx, int* dst)
		    {
		       var n = math.countbits(mask);

		       for (var k = 0; k < 8; k++) { dst[k] = baseIdx + math.tzcnt(mask); mask &= mask - 1; }

		       if (n > 8)
		       {
		          for (var k = 8; k < 16; k++) { dst[k] = baseIdx + math.tzcnt(mask); mask &= mask - 1; }

		          if (n > 16)
		          {
		             for (var k = 16; k < 24; k++) { dst[k] = baseIdx + math.tzcnt(mask); mask &= mask - 1; }

		             if (n > 24)
		                for (var k = 24; k < 32; k++) { dst[k] = baseIdx + math.tzcnt(mask); mask &= mask - 1; }
		          }
		       }

		       return n;
		    }

		    // Returns false once the buffer is full, so the caller can stop scanning.
		    static bool FlattenBounded(uint mask, int baseIdx, int* dst, ref int count, int capacity)
		    {
		       while (mask != 0)
		       {
		          if (count == capacity) return false;
		          dst[count++] = baseIdx + math.tzcnt(mask);
		          mask &= mask - 1;
		       }

		       return count < capacity;
		    }
		}
		
		#endregion
	}
}