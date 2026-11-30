using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Json.Schema.Runtime
{
	[StructLayout(LayoutKind.Sequential)]
	public partial struct NativeJsonSchema : IDisposable
	{
		public const int InvalidNodeIndex = int.MinValue;

		private NativeArray<RuntimeJsonSchemaNode> _nodes;
		private NativeArray<RuntimeJsonSchemaProperty> _properties;

		internal NativeJsonSchema(in NativeArray<RuntimeJsonSchemaNode> nodes,
			in NativeArray<RuntimeJsonSchemaProperty> properties)
		{
			_nodes = nodes;
			_properties = properties;
		}

		public bool IsCreated => _nodes.IsCreated;
		public NativeArray<RuntimeJsonSchemaNode>.ReadOnly Nodes => _nodes.AsReadOnly();
		public NativeArray<RuntimeJsonSchemaProperty>.ReadOnly Properties => _properties.AsReadOnly();

		/// <summary>Unsafe view for <see cref="JsonValidator"/>; valid while this schema is alive.</summary>
		public unsafe JsonSchemaView AsView()
		{
			if (IsCreated == false)
				return default;

			return new JsonSchemaView((RuntimeJsonSchemaNode*)_nodes.GetUnsafeReadOnlyPtr(), _nodes.Length,
				(RuntimeJsonSchemaProperty*)_properties.GetUnsafeReadOnlyPtr(), _properties.Length);
		}

		public void Dispose()
		{
			if (_nodes.IsCreated)
				_nodes.Dispose();
			
			if (_properties.IsCreated)
				_properties.Dispose();
		}

		[StructLayout(LayoutKind.Sequential)]
		public struct SharedContext : IDisposable
		{
			public NativeList<RuntimeJsonSchemaNode> Nodes;
			public NativeList<RuntimeJsonSchemaProperty> Properties;
			public NativeHashMap<RuntimeJsonSchemaNode, int> NodeIndexMap;
			public NativeHashMap<FNV1aHash, int> ObjectIndexMap;
			public NativeHashMap<int, int> LocalToNodeIndexMap;
			public int NextUnresolvedId;

			public SharedContext(int capacity, int mapCapacity, Allocator allocator = Allocator.Temp)
			{
				Nodes = new NativeList<RuntimeJsonSchemaNode>(capacity, allocator);
				Properties = new NativeList<RuntimeJsonSchemaProperty>(capacity, allocator);
				NodeIndexMap = new NativeHashMap<RuntimeJsonSchemaNode, int>(mapCapacity, allocator);
				ObjectIndexMap = new NativeHashMap<FNV1aHash, int>(mapCapacity, allocator);
				LocalToNodeIndexMap = new NativeHashMap<int, int>(mapCapacity, allocator);
				NextUnresolvedId = -1;
			}

			public void Dispose()
			{
				Nodes.Dispose();
				Properties.Dispose();
				NodeIndexMap.Dispose();
				ObjectIndexMap.Dispose();
				LocalToNodeIndexMap.Dispose();
			}
		}
	}
}