using System;
using System.Runtime.InteropServices;
using Saesentsessis.Json.Schema.Runtime;
using Saesentsessis.Json.Schema.Utils;
using Unity.Collections;
#if UNITY_6000_0_OR_NEWER
using EntityId = UnityEngine.EntityId;
#else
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
			NativeArray<RuntimeJsonSchemaNode> nodes;
			NativeArray<RuntimeJsonSchemaProperty> properties = default;

			switch (schema)
			{
				case JsonBooleanSchema:
					nodes = new NativeArray<RuntimeJsonSchemaNode>(1, allocator,
						NativeArrayOptions.UninitializedMemory);
					nodes[0] = RuntimeJsonSchemaNode.CreateBoolean();

					break;
				case JsonNumberSchema numberSchema:
					nodes = new NativeArray<RuntimeJsonSchemaNode>(1, allocator,
						NativeArrayOptions.UninitializedMemory);
					nodes[0] =
						RuntimeJsonSchemaNode.CreateNumber(numberSchema.Options, numberSchema.Min, numberSchema.Max);

					break;
				case JsonStringSchema stringSchema:
					nodes = new NativeArray<RuntimeJsonSchemaNode>(1, allocator,
						NativeArrayOptions.UninitializedMemory);
					nodes[0] = RuntimeJsonSchemaNode.CreateString(stringSchema.Options, stringSchema.MinLength, stringSchema.MaxLength);

					break;
				case JsonArraySchema arraySchema:
					var shared = new SharedContext(4, 4);
					var managed = new ManagedContext(4);

					var rootLocalId = shared.NextUnresolvedId--;
					managed.InstanceToLocalMap.Add(id, rootLocalId);
					managed.ActiveStack.Add(rootLocalId);

					var rootIndex = StepArray(arraySchema, ref shared, ref managed);

					shared.LocalToNodeIndexMap.Add(rootLocalId, rootIndex);

					ResolveLocalReferences(ref shared);

					nodes = shared.Nodes.ToArray(allocator);
					properties = shared.Properties.Length > 0 ? shared.Properties.ToArray(allocator) : default;

					if (entityNodeMap.IsCreated)
						ExtractMapping(entityNodeMap, ref shared, ref managed);

					shared.Dispose();
					managed.Dispose();

					break;
				case JsonObjectSchema objectSchema:
					shared = new SharedContext(8, 4);
					managed = new ManagedContext(4);

					rootLocalId = shared.NextUnresolvedId--;
					managed.InstanceToLocalMap.Add(id, rootLocalId);
					managed.ActiveStack.Add(rootLocalId);

					rootIndex = StepObject(objectSchema, ref shared, ref managed);

					shared.LocalToNodeIndexMap.Add(rootLocalId, rootIndex);

					ResolveLocalReferences(ref shared);

					nodes = shared.Nodes.ToArray(allocator);
					properties = shared.Properties.Length > 0 ? shared.Properties.ToArray(allocator) : default;

					if (entityNodeMap.IsCreated)
						ExtractMapping(entityNodeMap, ref shared, ref managed);

					shared.Dispose();
					managed.Dispose();

					break;
				case JsonReferenceSchema:
					throw new ArgumentException("Schema can't start with a reference to another schema.");
				default:
					nodes = new NativeArray<RuntimeJsonSchemaNode>(1, allocator,
						NativeArrayOptions.UninitializedMemory);
					nodes[0] = RuntimeJsonSchemaNode.CreateNull();

					break;
			}

			return new NativeJsonSchema(nodes, properties);
		}

		private static int StepProperty(IJsonSchemaNode node, ref SharedContext sharedCtx,
			ref ManagedContext managedCtx)
		{
			RuntimeJsonSchemaNode runtimeSchema;

			switch (node)
			{
				case JsonBooleanSchema:
					runtimeSchema = RuntimeJsonSchemaNode.Boolean;
					break;
				case JsonStringSchema stringNode:
					runtimeSchema = RuntimeJsonSchemaNode.CreateString(stringNode.Options, stringNode.MinLength, stringNode.MaxLength);
					break;
				case JsonNumberSchema numberNode:
					runtimeSchema =
						RuntimeJsonSchemaNode.CreateNumber(numberNode.Options, numberNode.Min, numberNode.Max);
					break;
				case JsonArraySchema arraySchema:
					return StepArray(arraySchema, ref sharedCtx, ref managedCtx);
				case JsonObjectSchema objectSchema:
					return StepObject(objectSchema, ref sharedCtx, ref managedCtx);
				case JsonReferenceSchema referenceSchema:
					return StepReference(referenceSchema, ref sharedCtx, ref managedCtx);
				default:
					runtimeSchema = RuntimeJsonSchemaNode.Null;
					break;
			}

			if (sharedCtx.NodeIndexMap.TryGetValue(runtimeSchema, out var nodeIndex))
				return nodeIndex;

			nodeIndex = sharedCtx.Nodes.Length;
			sharedCtx.Nodes.Add(runtimeSchema);
			sharedCtx.NodeIndexMap.Add(runtimeSchema, nodeIndex);

			return nodeIndex;
		}

		private static int StepArray(JsonArraySchema array, ref SharedContext sharedCtx, ref ManagedContext managedCtx)
		{
			var elementIndex = StepProperty(array.Element, ref sharedCtx, ref managedCtx);

			var runtimeSchema = RuntimeJsonSchemaNode.CreateArray(elementIndex, array.EnforceUniqueElements);

			if (sharedCtx.NodeIndexMap.TryGetValue(runtimeSchema, out var nodeIndex))
				return nodeIndex;

			nodeIndex = sharedCtx.Nodes.Length;
			sharedCtx.Nodes.Add(runtimeSchema);
			sharedCtx.NodeIndexMap.Add(runtimeSchema, nodeIndex);

			return nodeIndex;
		}

		private static int StepObject(JsonObjectSchema obj, ref SharedContext sharedCtx, ref ManagedContext managedCtx)
		{
			var hash = FNV1aHash.Default;

			var localProperties = new NativeArray<RuntimeJsonSchemaProperty>(obj.TotalPropertyCount, Allocator.Temp,
				NativeArrayOptions.UninitializedMemory);

			var propertyCount = sharedCtx.Properties.Length;

			var localIndex = 0;
			foreach (var property in obj.Required)
			{
				var propertyHash = 0;

				if (string.IsNullOrEmpty(property.Key) == false)
					propertyHash = StringUtils.CalculateFNV1aHash(property.Key);

				var runtimeProperty = localProperties[localIndex++] = new RuntimeJsonSchemaProperty(
					propertyHash,
					StepProperty(property.Value, ref sharedCtx, ref managedCtx)
				);

				hash.Combine(runtimeProperty.GetHashCode());
				hash.Combine(runtimeProperty.NodeIndex);
			}

			foreach (var property in obj.Optional)
			{
				var propertyHash = 0;

				if (string.IsNullOrEmpty(property.Key) == false)
					propertyHash = StringUtils.CalculateFNV1aHash(property.Key);

				var runtimeProperty = localProperties[localIndex++] = new RuntimeJsonSchemaProperty(
					propertyHash,
					StepProperty(property.Value, ref sharedCtx, ref managedCtx)
				);

				hash.Combine(runtimeProperty.GetHashCode());
				hash.Combine(runtimeProperty.NodeIndex);
			}

			hash.Combine(obj.RequiredPropertyCount);
			hash.Combine(obj.OptionalPropertyCount);
			hash.Combine(obj.AllowAdditionalProperties ? 1 : -1);

			// Fast Path:
			// If properties length has changed - one or more child properties was new. Thus, the parent must be new.
			// Alternatively, if the hash exists inside object map, it's a known duplicate.
			if (propertyCount == sharedCtx.Properties.Length &&
			    sharedCtx.ObjectIndexMap.TryGetValue(hash, out var nodeIndex))
			{
				localProperties.Dispose();
				return nodeIndex;
			}

			// Otherwise, we found a unique object schema.
			var propertyIndex = sharedCtx.Properties.Length;
			sharedCtx.Properties.AddRange(localProperties);

			nodeIndex = sharedCtx.Nodes.Length;
			var runtimeSchema = RuntimeJsonSchemaNode.CreateObject(propertyIndex, obj.RequiredPropertyCount,
				obj.OptionalPropertyCount, obj.AllowAdditionalProperties);

			sharedCtx.Nodes.Add(runtimeSchema);
			sharedCtx.ObjectIndexMap.Add(hash, nodeIndex);

			localProperties.Dispose();
			return nodeIndex;
		}

		private static int StepReference(JsonReferenceSchema reference, ref SharedContext sharedCtx,
			ref ManagedContext managedCtx)
		{
			if (reference.Reference == null)
				return StepProperty(null, ref sharedCtx, ref managedCtx);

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

				var nativeCtx = new NativeContext(4, schema.Nodes, schema.Properties);

				try
				{
					nodeIndex = StepNativeSchema(ref sharedCtx, ref nativeCtx);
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

				var resolvedIndex = sharedCtx.LocalToNodeIndexMap[property.NodeIndex];

				property = new RuntimeJsonSchemaProperty(property.GetHashCode(), resolvedIndex);
			}

			// Resolve array element fields
			ref var nodes = ref sharedCtx.Nodes;

			for (var i = nodes.Length - 1; i >= 0; i--)
			{
				ref var node = ref nodes.ElementAt(i);

				if (node.Type != JsonSchemaType.Array || node.ArrayElementSchemaIndex >= 0)
					continue;

				node = RuntimeJsonSchemaNode.CreateArray(sharedCtx.LocalToNodeIndexMap[node.ArrayElementSchemaIndex],
					node.EnforceUniqueElements);
			}
		}

		private static void ExtractMapping(NativeHashMap<EntityId, int> entityNodeMap,
			ref SharedContext sharedCtx, ref ManagedContext managedCtx)
		{
			foreach (var pair in managedCtx.InstanceToLocalMap)
				entityNodeMap[pair.Key] = sharedCtx.LocalToNodeIndexMap[pair.Value];
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct SharedContext : IDisposable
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