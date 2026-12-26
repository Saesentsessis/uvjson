using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Utils
{
	[BurstCompile]
	internal static class StringUtils
	{
		internal const ulong FNV64Offset = 14695981039346656037;
		internal const ulong FNV64Prime = 1099511628211;
		
		// ReSharper disable once InconsistentNaming
		public static int CalculateFNV1aHash(ReadOnlySpan<byte> data)
		{
			unchecked
			{
				var hash = FNV64Offset;
				
				foreach (var c in data)
				{
					hash ^= c;
					hash *= FNV64Prime;
				}
				return (int)hash;
			}
		}
		
		// ReSharper disable once InconsistentNaming
		public static int CalculateFNV1aHash(ReadOnlySpan<char> data)
		{
			unchecked
			{
				var hash = FNV64Offset;
        
				for (int i = 0; i < data.Length; i++)
				{
					uint c = data[i];

					// 1-byte ASCII (99% of your JSON schema content will hit this fast-path)
					if (c <= 0x7F)
					{
						hash ^= c;
						hash *= FNV64Prime;
					}
					// 2-byte UTF-8
					else if (c <= 0x7FF)
					{
						hash ^= 0xC0 | (c >> 6);
						hash *= FNV64Prime;
                
						hash ^= 0x80 | (c & 0x3F);
						hash *= FNV64Prime;
					}
					// 4-byte UTF-8 (Surrogate pairs / Emojis)
					else if (c >= 0xD800 && c <= 0xDBFF && i + 1 < data.Length)
					{
						uint lowSurrogate = data[++i];
						uint codepoint = 0x10000 + ((c - 0xD800) << 10) + (lowSurrogate - 0xDC00);
                
						hash ^= 0xF0 | (codepoint >> 18);
						hash *= FNV64Prime;
                
						hash ^= 0x80 | ((codepoint >> 12) & 0x3F);
						hash *= FNV64Prime;
                
						hash ^= 0x80 | ((codepoint >> 6) & 0x3F);
						hash *= FNV64Prime;
                
						hash ^= 0x80 | (codepoint & 0x3F);
						hash *= FNV64Prime;
					}
					// 3-byte UTF-8 (Most standard non-ASCII characters)
					else 
					{
						hash ^= 0xE0 | (c >> 12);
						hash *= FNV64Prime;
                
						hash ^= 0x80 | ((c >> 6) & 0x3F);
						hash *= FNV64Prime;
                
						hash ^= 0x80 | (c & 0x3F);
						hash *= FNV64Prime;
					}
				}

				return (int)hash;
			}
		}

		[BurstCompile(DisableSafetyChecks = true)]
		public static unsafe void RemoveDuplicates(
			[ReadOnly] in NativeArray<byte> utf8String,
			ref UnsafeList<RangeInt> ranges)
		{
			if (ranges.Length <= 1)
				return;
			
			using var nameHashes = new UnsafeHashSet<int>(ranges.Length, Allocator.Temp);
			
			var dataPtr = (byte*)utf8String.GetUnsafeReadOnlyPtr();
			var rangePtr = ranges.Ptr;

			for (var i = ranges.Length - 1; i >= 0; i--)
			{
				ref readonly var range = ref *rangePtr;
				var span = new ReadOnlySpan<byte>(dataPtr + range.start, range.length);
				var hash = CalculateFNV1aHash(span);

				if (nameHashes.Add(hash))
					continue;
				
				ranges.RemoveAtSwapBack(i);
			}
		}

		[BurstCompile(DisableSafetyChecks = true)]
		public static unsafe void RemoveDuplicatesExact(
			[ReadOnly] in NativeArray<byte> utf8String,
			ref UnsafeList<RangeInt> ranges)
		{
			if (ranges.Length <= 1)
				return;
			
			var dataPtr = (byte*)utf8String.GetUnsafeReadOnlyPtr();
			var seen = new UnsafeHashMap<int, RangeInt>(ranges.Length, Allocator.Temp);
			var rangePtr = ranges.Ptr;

			for (var i = ranges.Length - 1; i >= 0; i--)
			{
				ref readonly var range = ref *rangePtr;
				var span = new ReadOnlySpan<byte>(dataPtr + range.start, range.length);
				var hash = CalculateFNV1aHash(span);

				if (seen.TryGetValue(hash, out var existingRange))
				{
					if (range.length != existingRange.length == false)
						continue;
					
					if (UnsafeUtility.MemCmp(dataPtr + range.start, dataPtr + existingRange.start, range.length) == 0)
						continue;
					
					ranges.RemoveAtSwapBack(i);
					continue;
				}
				
				seen.Add(hash, range);
			}
			
			seen.Dispose();
		}
	}
}