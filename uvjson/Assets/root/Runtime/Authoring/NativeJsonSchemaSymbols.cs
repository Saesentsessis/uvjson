using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Authoring
{
	public struct NativeJsonSchemaSymbols : IDisposable
	{
		private NativeHashMap<int, RangeInt> _hashToRangeMap;
		private NativeHashMap<int, RangeInt> _nodeToRangeMap;
		private NativeArray<byte>.ReadOnly _utf8String;
		
		public bool IsCreated => _hashToRangeMap.IsCreated;

		/// <summary>The names in every <c>#anchor</c> and <c>#ref</c>, by the FNV-1a of their UTF-8 text.</summary>
		public NativeHashMap<int, RangeInt>.ReadOnly HashToRangeMap => _hashToRangeMap.AsReadOnly();

		/// <summary>The name of a node that has an <c>#anchor</c>, or that a <c>#ref</c> to another file leads to.</summary>
		public NativeHashMap<int, RangeInt>.ReadOnly NodeToRangeMap => _nodeToRangeMap.AsReadOnly();

		/// <summary>The text of all names. A name can be part of another one, or start with its end.</summary>
		public NativeArray<byte>.ReadOnly Text => _utf8String;

		public readonly ReadOnlySpan<byte> Get(RangeInt range) => _utf8String.AsReadOnlySpan().Slice(range.start, range.length);
		public readonly unsafe byte* GetElementAt(int index) => (byte*)_utf8String.GetUnsafeReadOnlyPtr() + index;

		internal NativeJsonSchemaSymbols(in NativeHashMap<int, RangeInt> hashToRangeMap,
			in NativeHashMap<int, RangeInt> nodeToRangeMap, in NativeArray<byte>.ReadOnly utf8String)
		{
			_nodeToRangeMap = nodeToRangeMap;
			_hashToRangeMap = hashToRangeMap;
			_utf8String = utf8String;
		}
		
		public void Dispose()
		{
			if (IsCreated == false)
				return;
			
			_hashToRangeMap.Dispose();
			_nodeToRangeMap.Dispose();
		}
	}
}