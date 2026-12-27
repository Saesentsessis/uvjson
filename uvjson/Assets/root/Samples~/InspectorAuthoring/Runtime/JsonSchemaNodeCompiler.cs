using System;
using System.Runtime.InteropServices;
using System.Text;
using Saesentsessis.Json.Schema.Compiler;
using Saesentsessis.Json.Schema.Utils;
using Unity.Collections;
using UnityEngine;
#if UNITY_6000_0_OR_NEWER == false
using EntityId = System.Int32;
#endif

namespace Saesentsessis.Json.Schema.Authoring
{
	/// <summary>Compiles a tree of <see cref="IJsonSchemaNode"/> into a <see cref="NativeJsonSchema"/>.</summary>
	internal static partial class JsonSchemaNodeCompiler
	{
		public static NativeJsonSchema Compile(IJsonSchemaNode schema, EntityId id, Allocator allocator,
			NativeHashMap<EntityId, int> entityNodeMap = default)
		{
			if (schema is JsonReferenceSchema)
				throw new ArgumentException("Schema can't start with a reference to another schema.");

			var shared = new SharedContext(8, 4);
			var managed = new ManagedContext(4);

			try
			{
				var rootLocalId = shared.NextUnresolvedId--;
				managed.InstanceToLocalMap.Add(id, rootLocalId);
				managed.ActiveStack.Add(rootLocalId);

				var rootIndex = StepProperty(schema, ref shared, ref managed);

				shared.LocalToNodeIndexMap.Add(rootLocalId, rootIndex);

				ResolveNullableCopies(ref shared);
				ResolveLocalReferences(ref shared);
				ResolveUniqueKeys(ref shared);

				// The root is the last node, but nullable copies of others may have come after it
				if (rootIndex != shared.Nodes.Length - 1)
				{
					var root = shared.Nodes[rootIndex];
					shared.Nodes.Add(root);
				}

				if (entityNodeMap.IsCreated)
					ExtractMapping(entityNodeMap, ref shared, ref managed);

				var properties = shared.Properties.AsArray();
				var keys = SchemaTextCompactor.CompactKeys(properties, shared.Keys.AsArray(), Allocator.Temp);

				return new NativeJsonSchema(shared.Nodes.AsArray(), properties, keys, allocator);
			}
			finally
			{
				shared.Dispose();
				managed.Dispose();
			}
		}

		private static int StepProperty(IJsonSchemaNode node, ref SharedContext sharedCtx,
			ref ManagedContext managedCtx)
		{
			RuntimeJsonSchemaNode runtimeSchema;

			switch (node)
			{
				case JsonAnySchema:
					runtimeSchema = RuntimeJsonSchemaNode.Any;
					break;
				case JsonBooleanSchema:
					runtimeSchema = RuntimeJsonSchemaNode.Boolean;
					break;
				case JsonStringSchema stringNode:
					runtimeSchema = RuntimeJsonSchemaNode.CreateString(stringNode.Options, stringNode.MinLength, stringNode.MaxLength);
					break;
				case JsonNumberSchema numberNode:
					runtimeSchema = numberNode.IsUnsigned
						? RuntimeJsonSchemaNode.CreateNumber(UnsignedMin(numberNode), UnsignedMax(numberNode))
						: RuntimeJsonSchemaNode.CreateNumber(numberNode.Options, numberNode.Min, numberNode.Max);
					break;
				case JsonArraySchema arraySchema:
					return StepArray(arraySchema, ref sharedCtx, ref managedCtx);
				case JsonObjectSchema objectSchema:
					return StepObject(objectSchema, ref sharedCtx, ref managedCtx);
				case JsonReferenceSchema referenceSchema:
					var nodeIndex = StepReference(referenceSchema, ref sharedCtx, ref managedCtx);
					return node.IsNullable ? GetOrAddNullable(nodeIndex, ref sharedCtx) : nodeIndex;
				default:
					// TryFindError reports it with its place
					throw new ArgumentException("A value has no type.");
			}

			return GetOrAddNode(runtimeSchema.WithNullable(node.IsNullable), ref sharedCtx);
		}

		private static int StepArray(JsonArraySchema array, ref SharedContext sharedCtx, ref ManagedContext managedCtx)
		{
			var elementIndex = StepProperty(array.Element, ref sharedCtx, ref managedCtx);

			var runtimeSchema = RuntimeJsonSchemaNode.CreateArray(elementIndex, array.EnforceUniqueElements,
				AddUniqueKey(array, ref sharedCtx)).WithNullable(array.IsNullable);

			return GetOrAddNode(runtimeSchema, ref sharedCtx);
		}

		private static int StepObject(JsonObjectSchema obj, ref SharedContext sharedCtx, ref ManagedContext managedCtx)
		{
			var localProperties = new NativeArray<RuntimeJsonSchemaProperty>(obj.TotalPropertyCount, Allocator.Temp,
				NativeArrayOptions.UninitializedMemory);

			var localIndex = 0;
			foreach (var property in obj.Required)
			{
				localProperties[localIndex++] = CreateProperty(property.Key,
					StepProperty(property.Value, ref sharedCtx, ref managedCtx), ref sharedCtx);
			}

			foreach (var property in obj.Optional)
			{
				localProperties[localIndex++] = CreateProperty(property.Key,
					StepProperty(property.Value, ref sharedCtx, ref managedCtx), ref sharedCtx);
			}

			var nodeIndex = GetOrAddObject(localProperties, obj.RequiredPropertyCount, obj.OptionalPropertyCount,
				obj.AllowAdditionalProperties, obj.IsNullable, ref sharedCtx);

			localProperties.Dispose();
			return nodeIndex;
		}

		// The same node, but null is accepted too. The node itself stays: others can refer to it
		private static int GetOrAddNullable(int nodeIndex, ref SharedContext sharedCtx)
		{
			if (nodeIndex >= 0)
			{
				var node = sharedCtx.Nodes[nodeIndex];
				return node.Type == JsonSchemaType.Any ? nodeIndex : GetOrAddNode(node.WithNullable(true), ref sharedCtx);
			}

			var localId = sharedCtx.NextUnresolvedId--;
			sharedCtx.LocalToNodeIndexMap.Add(localId, nodeIndex);
			sharedCtx.NullableCopies.Add(localId);
			return localId;
		}

		// Nullable twice is the same as once, so each one is first followed to a node that isn't one of these copies
		private static void ResolveNullableCopies(ref SharedContext sharedCtx)
		{
			var sources = new NativeArray<int>(sharedCtx.NullableCopies.Length, Allocator.Temp);

			for (var i = 0; i < sources.Length; i++)
				sources[i] = ResolveNodeIndex(sharedCtx.NullableCopies[i], ref sharedCtx);

			for (var i = 0; i < sources.Length; i++)
				sharedCtx.LocalToNodeIndexMap[sharedCtx.NullableCopies[i]] = GetOrAddNullable(sources[i], ref sharedCtx);

			sources.Dispose();
		}

		private static int GetOrAddNode(in RuntimeJsonSchemaNode node, ref SharedContext sharedCtx)
		{
			if (sharedCtx.NodeIndexMap.TryGetValue(node, out var nodeIndex))
				return nodeIndex;

			nodeIndex = sharedCtx.Nodes.Length;
			sharedCtx.Nodes.Add(node);
			sharedCtx.NodeIndexMap.Add(node, nodeIndex);

			return nodeIndex;
		}

		/// <param name="properties">The required ones first.</param>
		private static int GetOrAddObject(in NativeArray<RuntimeJsonSchemaProperty> properties, int requiredCount,
			int optionalCount, bool allowAdditional, bool isNullable, ref SharedContext sharedCtx)
		{
			var hash = FNV1aHash.Default;

			foreach (var property in properties)
			{
				hash.Combine(property.KeyOffset);
				hash.Combine(property.NodeIndex);
			}

			hash.Combine(requiredCount);
			hash.Combine(optionalCount);
			hash.Combine(allowAdditional ? 1 : -1);
			hash.Combine(isNullable ? 1 : -1);

			if (sharedCtx.ObjectIndexMap.TryGetValue(hash, out var nodeIndex))
				return nodeIndex;

			nodeIndex = sharedCtx.Nodes.Length;
			sharedCtx.Nodes.Add(RuntimeJsonSchemaNode.CreateObject(sharedCtx.Properties.Length, requiredCount, optionalCount,
				allowAdditional).WithNullable(isNullable));
			sharedCtx.Properties.AddRange(properties);
			sharedCtx.ObjectIndexMap.Add(hash, nodeIndex);

			return nodeIndex;
		}

		private static RuntimeJsonSchemaProperty CreateProperty(string key, int nodeIndex, ref SharedContext sharedCtx)
		{
			return sharedCtx.KeyTable.CreateProperty(ref sharedCtx.Keys, Encoding.UTF8.GetBytes(key ?? string.Empty), nodeIndex);
		}

		private static int StepReference(JsonReferenceSchema reference, ref SharedContext sharedCtx,
			ref ManagedContext managedCtx)
		{
			if (reference.Reference == null)
				throw new ArgumentException("A reference is empty.");

#if UNITY_6000_0_OR_NEWER
			var entityId = reference.Reference.GetEntityId();
#else
			var entityId = reference.Reference.GetInstanceID();
#endif

			if (managedCtx.InstanceToLocalMap.TryGetValue(entityId, out var localId) == false)
			{
				localId = sharedCtx.NextUnresolvedId--;
				managedCtx.InstanceToLocalMap.Add(entityId, localId);
			}

			if (sharedCtx.LocalToNodeIndexMap.TryGetValue(localId, out var nodeIndex))
				return nodeIndex;

			if (managedCtx.ActiveStack.Contains(localId))
				return localId;

			managedCtx.ActiveStack.Add(localId);

			// ReSharper disable once Unity.NoNullPatternMatching
			// Value was already checked for null at the start of the method
			if (reference.Reference is JsonSchemaDescriptorAsset container)
				nodeIndex = StepProperty(container.Root, ref sharedCtx, ref managedCtx);
			else
			{
				ref readonly var schema = ref reference.Reference.RuntimeSchema;

				if (schema.IsCreated == false)
					throw new ArgumentException($"The referenced schema \"{reference.Reference.name}\" can't be read.");

				var nativeCtx = new NativeContext(4, schema.Nodes, schema.Properties, schema.Keys);

				try
				{
					// The root is the last node
					nodeIndex = StepNativeNode(schema.Nodes.Length - 1, ref sharedCtx, ref nativeCtx);
				}
				finally
				{
					nativeCtx.Dispose();
				}
			}

			managedCtx.ActiveStack.Remove(localId);

			sharedCtx.LocalToNodeIndexMap.Add(localId, nodeIndex);

			return nodeIndex;
		}

		private static void ResolveLocalReferences(ref SharedContext sharedCtx)
		{
			// Resolve object property fields
			ref var properties = ref sharedCtx.Properties;

			for (var i = properties.Length - 1; i >= 0; i--)
			{
				ref var property = ref properties.ElementAt(i);

				if (property.NodeIndex >= 0)
					continue;

				property = property.WithNodeIndex(ResolveNodeIndex(property.NodeIndex, ref sharedCtx));
			}

			// Resolve array element fields
			ref var nodes = ref sharedCtx.Nodes;

			for (var i = nodes.Length - 1; i >= 0; i--)
			{
				ref var node = ref nodes.ElementAt(i);

				if (node.Type != JsonSchemaType.Array || node.ArrayElementSchemaIndex >= 0)
					continue;

				node = RuntimeJsonSchemaNode.CreateArray(ResolveNodeIndex(node.ArrayElementSchemaIndex, ref sharedCtx),
					node.EnforceUniqueElements, node.UniquePropertyIndex).WithNullable(node.IsNullable);
			}
		}

		// An asset whose root is a reference has the id of the next one until that is compiled. TryFindError has ruled out loops
		private static int ResolveNodeIndex(int index, ref SharedContext sharedCtx)
		{
			while (index < 0)
				index = sharedCtx.LocalToNodeIndexMap[index];

			return index;
		}

		private static void ExtractMapping(NativeHashMap<EntityId, int> entityNodeMap,
			ref SharedContext sharedCtx, ref ManagedContext managedCtx)
		{
			foreach (var pair in managedCtx.InstanceToLocalMap)
				entityNodeMap[pair.Key] = ResolveNodeIndex(pair.Value, ref sharedCtx);
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct SharedContext : IDisposable
		{
			public NativeList<RuntimeJsonSchemaNode> Nodes;
			public NativeList<RuntimeJsonSchemaProperty> Properties;
			public NativeList<byte> Keys;
			public SchemaKeyTable KeyTable;
			public NativeHashMap<RuntimeJsonSchemaNode, int> NodeIndexMap;
			public NativeHashMap<FNV1aHash, int> ObjectIndexMap;
			public NativeHashMap<int, int> LocalToNodeIndexMap;

			/// <summary>The ids of the nullable copies of nodes that weren't known yet.</summary>
			public NativeList<int> NullableCopies;
			public int NextUnresolvedId;

			public SharedContext(int capacity, int mapCapacity, Allocator allocator = Allocator.Temp)
			{
				Nodes = new NativeList<RuntimeJsonSchemaNode>(capacity, allocator);
				Properties = new NativeList<RuntimeJsonSchemaProperty>(capacity, allocator);
				Keys = new NativeList<byte>(capacity, allocator);
				KeyTable = new SchemaKeyTable(mapCapacity, allocator);
				NodeIndexMap = new NativeHashMap<RuntimeJsonSchemaNode, int>(mapCapacity, allocator);
				ObjectIndexMap = new NativeHashMap<FNV1aHash, int>(mapCapacity, allocator);
				LocalToNodeIndexMap = new NativeHashMap<int, int>(mapCapacity, allocator);
				NullableCopies = new NativeList<int>(mapCapacity, allocator);
				NextUnresolvedId = -1;
			}

			public void Dispose()
			{
				Nodes.Dispose();
				Properties.Dispose();
				Keys.Dispose();
				KeyTable.Dispose();
				NodeIndexMap.Dispose();
				ObjectIndexMap.Dispose();
				LocalToNodeIndexMap.Dispose();
				NullableCopies.Dispose();
			}
		}

		private struct ManagedContext : IDisposable
		{
			public NativeHashMap<EntityId, int> InstanceToLocalMap;
			public NativeHashSet<int> ActiveStack;

			public ManagedContext(int mapCapacity, Allocator allocator = Allocator.Temp)
			{
				InstanceToLocalMap = new NativeHashMap<EntityId, int>(mapCapacity, allocator);
				ActiveStack = new NativeHashSet<int>(mapCapacity, allocator);
			}

			public void Dispose()
			{
				InstanceToLocalMap.Dispose();
				ActiveStack.Dispose();
			}
		}
	}
}