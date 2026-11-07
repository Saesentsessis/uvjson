using System;
using System.Runtime.InteropServices;
using Saesentsessis.Json.Schema.Runtime;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace Saesentsessis.Json.Schema
{
	/// <summary>
	/// Data blob layout:
	/// 4 bytes - nodes.Length
	/// 4 bytes - properties.Length
	/// 24 * nodes.Length bytes - nodes
	/// 8 * properties.Length bytes - properties
	/// </summary>
	public sealed class JsonSchemaDataBlob : JsonSchemaDescriptor, ISerializationCallbackReceiver
	{
		[SerializeField, HideInInspector] private byte[] data;
		
		[NonSerialized] private NativeJsonSchema _schema;
		[NonSerialized] private GCHandle _dataHandle;
		
#if ENABLE_UNITY_COLLECTIONS_CHECKS
		// State field to track the safety handle lifecycle
		[NonSerialized] private AtomicSafetyHandle _safetyHandle;
#endif

		public override bool IsRuntimeSchemaCreated => _schema.IsCreated;

		public override ref readonly NativeJsonSchema RuntimeSchema
		{
			get
			{
				EnsureSchemaInitialized();
				
				return ref _schema;
			}
		}

		private void OnDisable()
		{
			Dispose();
		}

		private void OnDestroy()
		{
			Dispose();
		}

		private unsafe void EnsureSchemaInitialized()
		{
			if (IsRuntimeSchemaCreated)
				return;

			if (_dataHandle.IsAllocated)
				_dataHandle.Free();
			
			_dataHandle = GCHandle.Alloc(data, GCHandleType.Pinned);
			
			var bytePtr = (byte*)_dataHandle.AddrOfPinnedObject().ToPointer();
			
			var nodeLength = *(int*)bytePtr;
			var propertyLength = *(int*)(bytePtr + sizeof(int));

			var nodes =
				NativeArrayUnsafeUtility.ConvertExistingDataToNativeArray<RuntimeJsonSchemaNode>(bytePtr + 8,
					nodeLength, Allocator.None);
			
			var properties = NativeArrayUnsafeUtility.ConvertExistingDataToNativeArray<RuntimeJsonSchemaProperty>(
				bytePtr + 8 + nodeLength * UnsafeUtility.SizeOf<RuntimeJsonSchemaNode>(), propertyLength, Allocator.None);
			
#if ENABLE_UNITY_COLLECTIONS_CHECKS
			// Create the safety handle and assign it to both arrays
			_safetyHandle = AtomicSafetyHandle.Create();
			AtomicSafetyHandle.SetAllowReadOrWriteAccess(_safetyHandle, true);
			NativeArrayUnsafeUtility.SetAtomicSafetyHandle(ref nodes, _safetyHandle);
			NativeArrayUnsafeUtility.SetAtomicSafetyHandle(ref properties, _safetyHandle);
#endif

			_schema = new NativeJsonSchema(nodes, properties);
		}
		
		internal void InjectData(byte[] compiledData)
		{
			data = compiledData;
		}

		[ContextMenu(nameof(Dispose))]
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
			_schema = default;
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