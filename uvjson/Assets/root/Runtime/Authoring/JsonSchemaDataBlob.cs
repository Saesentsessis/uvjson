using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Authoring
{
	/// <summary>
	/// Data blob layout:
	/// 16 bytes - <see cref="Header"/>
	/// 24 * NodeCount bytes - nodes
	/// 16 * PropertyCount bytes - properties
	/// KeyByteCount bytes - UTF-8 text of the property keys
	/// </summary>
	public sealed class JsonSchemaDataBlob : JsonSchemaDescriptor, ISerializationCallbackReceiver
	{
		[SerializeField, HideInInspector] private byte[] data;
		
		[NonSerialized] private NativeJsonSchema _schema;

		/// <summary>The lengths of the blocks that follow it. 16 bytes, so the nodes after it are aligned to 8.</summary>
		[StructLayout(LayoutKind.Sequential, Size = 16)]
		internal struct Header
		{
			/// <summary>"uvj" and the version of the layout, raised whenever it or a stored struct changes.</summary>
			public const int CurrentFormat = 0x04_6A_76_75;

			public int NodeCount;
			public int PropertyCount;
			public int KeyByteCount;
			public int Format;

			public readonly long ByteSize => UnsafeUtility.SizeOf<Header>()
			                                 + (long)NodeCount * UnsafeUtility.SizeOf<RuntimeJsonSchemaNode>()
			                                 + (long)PropertyCount * UnsafeUtility.SizeOf<RuntimeJsonSchemaProperty>()
			                                 + KeyByteCount;
		}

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

			if (HasCurrentFormat() == false)
			{
				Debug.LogError($"\"{name}\" was built by another version of the package. Reimport the schema, and rebuild any AssetBundle that contains it.", this);
				return;
			}

#if UNITY_6000_0_OR_NEWER
			const Allocator allocator = Allocator.Domain;
#else
			const Allocator allocator = Allocator.Persistent;
#endif

			// A native copy, not views into the managed array: it is aligned, and padded after the keys
			fixed (byte* dataPtr = data)
			{
				var header = *(Header*)dataPtr;
				var blockPtr = dataPtr + UnsafeUtility.SizeOf<Header>();

				var nodes = NextBlock<RuntimeJsonSchemaNode>(ref blockPtr, header.NodeCount);
				var properties = NextBlock<RuntimeJsonSchemaProperty>(ref blockPtr, header.PropertyCount);
				var keys = NextBlock<byte>(ref blockPtr, header.KeyByteCount);

				_schema = new NativeJsonSchema(nodes, properties, keys, allocator);
			}
		}

		private static unsafe NativeArray<T> NextBlock<T>(ref byte* blockPtr, int length) where T : unmanaged
		{
			var array = NativeArrayUnsafeUtility.ConvertExistingDataToNativeArray<T>(blockPtr, length, Allocator.None);

#if ENABLE_UNITY_COLLECTIONS_CHECKS
			NativeArrayUnsafeUtility.SetAtomicSafetyHandle(ref array, AtomicSafetyHandle.GetTempMemoryHandle());
#endif

			blockPtr += (long)length * UnsafeUtility.SizeOf<T>();

			return array;
		}

		// An asset built into a bundle keeps the layout of the package version that built it
		private unsafe bool HasCurrentFormat()
		{
			if (data == null || data.Length < UnsafeUtility.SizeOf<Header>())
				return false;

			fixed (byte* dataPtr = data)
			{
				var header = *(Header*)dataPtr;

				return header.Format == Header.CurrentFormat && header.ByteSize == data.Length;
			}
		}
		
		internal void InjectData(byte[] compiledData)
		{
			// The next read builds the schema from the new data
			Dispose();
			data = compiledData;
		}

		[ContextMenu(nameof(Dispose))]
		private void Dispose()
		{
			// Throws in the Editor if a job is still reading the schema
			_schema.Dispose();
			_schema = default;
		}

		public void OnBeforeSerialize()
		{
			// Noop
		}

		public void OnAfterDeserialize()
		{
			// Unity has just replaced the serialized data but left the [NonSerialized] schema of the old one alive.
			// Freeing native memory is allowed off the main thread, where this can run
			Dispose();
		}
	}
}