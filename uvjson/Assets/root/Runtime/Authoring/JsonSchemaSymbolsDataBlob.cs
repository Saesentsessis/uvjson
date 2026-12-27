using System;
using System.Runtime.InteropServices;
using Saesentsessis.Json.Schema.Utils;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Authoring
{
	/// <summary>
	/// The names in the <c>#anchor</c>s and <c>#ref</c>s of a schema file, which the schema itself doesn't need. The names of its
	/// properties are in the schema (<see cref="Runtime.NativeJsonSchema.Keys"/>).
	/// </summary>
	/// <remarks>
	/// Layout: how many names and named nodes there are (4 bytes each), the ranges of the names (8 each), the nodes' indices and
	/// which of the names they have (8 each), and the UTF-8 text, where names can share parts.
	/// </remarks>
	public sealed class JsonSchemaSymbolsDataBlob : ScriptableObject, ISerializationCallbackReceiver
	{
		[SerializeField, HideInInspector] private byte[] data;

		[NonSerialized] private NativeJsonSchemaSymbols _symbols;
		[NonSerialized] private GCHandle _dataHandle;

#if ENABLE_UNITY_COLLECTIONS_CHECKS
		// State field to track the safety handle lifecycle
		[NonSerialized] private AtomicSafetyHandle _safetyHandle;
#endif
		
		public ref readonly NativeJsonSchemaSymbols Symbols
		{
			get
			{
				EnsureSymbolsInitialized();
				return ref _symbols;
			}
		}
		
		public int ByteSize => data.Length;

		private void OnDisable()
		{
			Dispose();
		}

		private void OnDestroy()
		{
			Dispose();
		}

		private unsafe void EnsureSymbolsInitialized()
		{
#if UNITY_6000_0_OR_NEWER
			const Allocator allocator = Allocator.Domain;
#else
			const Allocator allocator = Allocator.Persistent;
#endif
			
			if (_symbols.IsCreated)
				return;

			if (_dataHandle.IsAllocated)
				_dataHandle.Free();
			
			_dataHandle = GCHandle.Alloc(data, GCHandleType.Pinned);
			
			var bytePtr = (byte*)_dataHandle.AddrOfPinnedObject().ToPointer();
			
			var nameCount = *(int*)bytePtr;
			var nodeNameCount = ((int*)bytePtr)[1];
			bytePtr += sizeof(int) * 2;

			var rangesByteSize = sizeof(RangeInt) * nameCount;
			var nodeNames = (int2*)(bytePtr + rangesByteSize);
			var stringPtr = (byte*)(nodeNames + nodeNameCount);
			
			var nameHashToRangeMap = new NativeHashMap<int, RangeInt>(nameCount, allocator);

			var stringLength = data.Length - (int)(stringPtr - (byte*)_dataHandle.AddrOfPinnedObject());
			var utf8String = NativeArrayUnsafeUtility.ConvertExistingDataToNativeArray<byte>(stringPtr, stringLength, Allocator.None);
			
#if ENABLE_UNITY_COLLECTIONS_CHECKS
			// Create the safety handle and assign it to byte array
			_safetyHandle = AtomicSafetyHandle.Create();
			NativeArrayUnsafeUtility.SetAtomicSafetyHandle(ref utf8String, _safetyHandle);
#endif
			var ranges = (RangeInt*)bytePtr;

			// Of two names with the same hash, only the first one can be found by it
			for (var i = 0; i < nameCount; i++)
			{
				var span = new ReadOnlySpan<byte>(stringPtr + ranges[i].start, ranges[i].length);
				nameHashToRangeMap.TryAdd(StringUtils.CalculateFNV1aHash(span), ranges[i]);
			}

			var nodeToRangeMap = new NativeHashMap<int, RangeInt>(nodeNameCount, allocator);

			for (var i = 0; i < nodeNameCount; i++)
			{
				if ((uint)nodeNames[i].y < (uint)nameCount)
					nodeToRangeMap.TryAdd(nodeNames[i].x, ranges[nodeNames[i].y]);
			}

			_symbols = new NativeJsonSchemaSymbols(nameHashToRangeMap, nodeToRangeMap, utf8String.AsReadOnly());
		}
		
		internal void InjectData(byte[] compiledData)
		{
			// The next read builds the symbols from the new data
			Dispose();
			data = compiledData;
		}
		
		private void Dispose()
		{
			if (_dataHandle.IsAllocated == false)
				return;
			
#if ENABLE_UNITY_COLLECTIONS_CHECKS
			// Release the safety handle before unpinning the memory.
			// If a Burst Job is currently reading this schema when Dispose is called, 
			// this Release call will immediately throw a Unity Safety exception, successfully 
			// preventing a race condition and protecting your managed array.
			AtomicSafetyHandle.Release(_safetyHandle);
#endif
			
			_dataHandle.Free();
			_symbols.Dispose();
		}

		public void OnBeforeSerialize()
		{
			// Noop
		}

		public void OnAfterDeserialize()
		{
			// Unity just hot-swapped the serialized 'data' array. 
			// We MUST forcefully tear down the old unmanaged state because 
			// the C++ serializer left our [NonSerialized] fields alive.
        
			// This is safe to call here because GCHandle.Free and AtomicSafetyHandle.Release
			// do not rely on the main thread API.
			Dispose();
		}
	}
}