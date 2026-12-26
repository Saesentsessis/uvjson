using System;
using System.Runtime.InteropServices;
using Saesentsessis.Json.Schema.Compiler;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Json.Schema
{
	[StructLayout(LayoutKind.Sequential)]
	public partial struct NativeJsonSchema : IDisposable
	{
		public const int InvalidNodeIndex = int.MinValue;

		/// <summary>
		/// Zero bytes after the key block, so that a key's text can be loaded with one 16-byte read wherever it starts.
		/// </summary>
		internal const int KeyPaddingBytes = 16;

		private NativeArray<RuntimeJsonSchemaNode> _nodes;
		private NativeArray<RuntimeJsonSchemaProperty> _properties;
		// The key block, its padding and the key tables (SchemaKeyTables)
		private NativeArray<byte> _keys;
		private int _keyByteCount;
		private JsonSchemaNeeds _needs;

		/// <summary>Copies a compiled schema into memory this one owns, with the padding the validators rely on.</summary>
		internal unsafe NativeJsonSchema(in NativeArray<RuntimeJsonSchemaNode> nodes,
			in NativeArray<RuntimeJsonSchemaProperty> properties, in NativeArray<byte> keys, Allocator allocator)
		{
			_nodes = new NativeArray<RuntimeJsonSchemaNode>(nodes, allocator);
			_properties = new NativeArray<RuntimeJsonSchemaProperty>(properties, allocator);

			MarkAnyValues((RuntimeJsonSchemaNode*)_nodes.GetUnsafePtr(), _nodes.Length,
				(RuntimeJsonSchemaProperty*)_properties.GetUnsafePtr(), _properties.Length);

			_needs = JsonSchemaNeeds.Of((RuntimeJsonSchemaNode*)_nodes.GetUnsafeReadOnlyPtr(), _nodes.Length);
			_keyByteCount = keys.Length;

			var tables = SchemaKeyTables.OffsetFrom(keys.Length);
			_keys = new NativeArray<byte>(tables + properties.Length * SchemaKeyTables.BytesPerProperty, allocator);
			NativeArray<byte>.Copy(keys, _keys, keys.Length);

			var keyBlock = (byte*)_keys.GetUnsafePtr();
			SchemaKeyTables.Build((RuntimeJsonSchemaNode*)_nodes.GetUnsafeReadOnlyPtr(), _nodes.Length,
				(RuntimeJsonSchemaProperty*)_properties.GetUnsafeReadOnlyPtr(), keyBlock, keyBlock + tables);
		}

		public bool IsCreated => _nodes.IsCreated;
		public NativeArray<RuntimeJsonSchemaNode>.ReadOnly Nodes => _nodes.AsReadOnly();
		public NativeArray<RuntimeJsonSchemaProperty>.ReadOnly Properties => _properties.AsReadOnly();

		/// <summary>UTF-8 text of the property keys (<see cref="RuntimeJsonSchemaProperty.KeyOffset"/>), some of them inside others.</summary>
		public NativeArray<byte>.ReadOnly Keys => _keys.IsCreated
			? _keys.GetSubArray(0, _keyByteCount).AsReadOnly()
			: default;

		/// <summary>Read-only view for <see cref="JsonValidator"/>; valid while this schema is alive.</summary>
		public unsafe JsonSchemaView AsView()
		{
			if (IsCreated == false)
				return default;

			var view = ViewOf((RuntimeJsonSchemaNode*)_nodes.GetUnsafeReadOnlyPtr(), _nodes.Length,
				(RuntimeJsonSchemaProperty*)_properties.GetUnsafeReadOnlyPtr(), _properties.Length,
				(byte*)_keys.GetUnsafeReadOnlyPtr(), _keyByteCount, _needs);

#if ENABLE_UNITY_COLLECTIONS_CHECKS
			// Dispose starts with the nodes, so nothing is freed while a job reads any of it
			view = new JsonSchemaView(view, NativeArrayUnsafeUtility.GetAtomicSafetyHandle(_nodes));
#endif
			return view;
		}

		/// <summary>The view of a schema from its own arrays; copies of them have no key tables after the keys.</summary>
		internal static unsafe JsonSchemaView ViewOf(RuntimeJsonSchemaNode* nodes, int nodeCount,
			RuntimeJsonSchemaProperty* properties, int propertyCount, byte* keys, int keyByteCount, JsonSchemaNeeds needs = default)
		{
			return new JsonSchemaView(nodes, nodeCount, properties, propertyCount, keys, keyByteCount,
				keys + SchemaKeyTables.OffsetFrom(keyByteCount), needs);
		}

		private static unsafe void MarkAnyValues(RuntimeJsonSchemaNode* nodes, int nodeCount, RuntimeJsonSchemaProperty* properties, int propertyCount)
		{
			for (var i = 0; i < nodeCount; i++)
			{
				if (nodes[i].Type != JsonSchemaType.Array || nodes[nodes[i].ArrayElementSchemaIndex].Type != JsonSchemaType.Any)
					continue;

				// #unique can't have such elements
				nodes[i] = RuntimeJsonSchemaNode.CreateArray(SchemaAnyIndex.Marked(nodes[i].ArrayElementSchemaIndex)).WithNullable(nodes[i].IsNullable);
			}

			for (var i = 0; i < propertyCount; i++)
			{
				if (nodes[properties[i].NodeIndex].Type == JsonSchemaType.Any)
					properties[i] = properties[i].WithNodeIndex(SchemaAnyIndex.Marked(properties[i].NodeIndex));
			}
		}

		public void Dispose()
		{
			if (_nodes.IsCreated)
				_nodes.Dispose();
			
			if (_properties.IsCreated)
				_properties.Dispose();

			if (_keys.IsCreated)
				_keys.Dispose();
		}
	}
}