using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Authoring
{
	public struct NativeJsonSchemaSymbols : IDisposable
	{
		private NativeHashMap<int, RangeInt> _hashToRangeMap;
		private NativeArray<byte>.ReadOnly _utf8String;
		
		public bool IsCreated => _hashToRangeMap.IsCreated;
		public NativeHashMap<int, RangeInt>.ReadOnly HashToRangeMap => _hashToRangeMap.AsReadOnly();
		public readonly ReadOnlySpan<byte> Get(RangeInt range) => _utf8String.AsReadOnlySpan().Slice(range.start, range.length);
		public readonly unsafe byte* GetElementAt(int index) => (byte*)_utf8String.GetUnsafeReadOnlyPtr() + index;

		internal NativeJsonSchemaSymbols(in NativeHashMap<int, RangeInt> hashToRangeMap, in NativeArray<byte>.ReadOnly utf8String)
		{
			_hashToRangeMap = hashToRangeMap;
			_utf8String = utf8String;
		}
		
		public void Dispose()
		{
			if (IsCreated == false)
				return;
			
			_hashToRangeMap.Dispose();
		}
	}
}