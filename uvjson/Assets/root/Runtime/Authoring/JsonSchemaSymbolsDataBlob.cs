using System;
using System.Runtime.InteropServices;
using Saesentsessis.Json.Schema.Runtime;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Authoring
{
	/// <summary>
	/// Data blob layout:
	/// 4 bytes - names.Length
	/// 8 * names.Length bytes - names
	/// Utf8 encoded string containing all names sequentially
	/// </summary>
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
			bytePtr += sizeof(int) * 2;

			var rangesByteSize = sizeof(RangeInt) * nameCount;
			var stringPtr = bytePtr + rangesByteSize;
			
			var nameHashToRangeMap = new NativeHashMap<int, RangeInt>(nameCount, allocator);

			var stringLength = data.Length - rangesByteSize - sizeof(int) * 2;
			var utf8String = NativeArrayUnsafeUtility.ConvertExistingDataToNativeArray<byte>(stringPtr, stringLength, Allocator.None);
			
#if ENABLE_UNITY_COLLECTIONS_CHECKS
			// Create the safety handle and assign it to byte array
			_safetyHandle = AtomicSafetyHandle.Create();
			NativeArrayUnsafeUtility.SetAtomicSafetyHandle(ref utf8String, _safetyHandle);
#endif
			var rangePtr = (RangeInt*)bytePtr;
			for (var nameIndex = nameCount - 1; nameIndex >= 0; nameIndex--)
			{
				ref readonly var range = ref *rangePtr++;
				var span = new ReadOnlySpan<byte>(stringPtr + range.start, range.length);
				nameHashToRangeMap.Add(StringUtils.CalculateFNV1aHash(span), range);
			}

			_symbols = new NativeJsonSchemaSymbols(nameHashToRangeMap, utf8String.AsReadOnly());
		}
		
		internal void InjectData(byte[] compiledData)
		{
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