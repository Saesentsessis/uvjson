using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Jobs;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEngine;
#if UNITY_6000_0_OR_NEWER == false
using EntityId = System.Int32;
#endif

namespace Saesentsessis.Json.Schema.Runtime
{
	[StructLayout(LayoutKind.Sequential)]
	public partial struct NativeJsonSchema : IDisposable
	{
		public const int InvalidNodeIndex = int.MinValue;

		private NativeArray<RuntimeJsonSchemaNode> _nodes;
		private NativeArray<RuntimeJsonSchemaProperty> _properties;

		public NativeJsonSchema(IJsonSchemaNode schema, EntityId id, Allocator allocator,
			NativeHashMap<EntityId, int> entityNodeMap = default)
		{
			_nodes = default;
			_properties = default;

			Traverse(schema, id, allocator, entityNodeMap, out this);
		}

		public NativeJsonSchema(NativeArray<byte> utf8String,
			NativeList<RuntimeJsonSchemaNode> externalNodes,
			NativeList<RuntimeJsonSchemaProperty> externalProperties,
			NativeHashMap<int, int> externalHashToGlobalNodeIndexMap,
			Allocator allocator)
		{
			_nodes = default;
			_properties = default;

			Traverse(utf8String, externalNodes, externalProperties, externalHashToGlobalNodeIndexMap, allocator,out this);
		}

		internal NativeJsonSchema(in NativeArray<RuntimeJsonSchemaNode> nodes,
			in NativeArray<RuntimeJsonSchemaProperty> properties)
		{
			_nodes = nodes;
			_properties = properties;
		}

		public bool IsCreated => _nodes.IsCreated;
		public NativeArray<RuntimeJsonSchemaNode>.ReadOnly Nodes => _nodes.AsReadOnly();
		public NativeArray<RuntimeJsonSchemaProperty>.ReadOnly Properties => _properties.AsReadOnly();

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

	#region Managed Traversal

	public partial struct NativeJsonSchema
	{
		private static void Traverse(IJsonSchemaNode schema, EntityId id, Allocator allocator,
			NativeHashMap<EntityId, int> entityNodeMap, out NativeJsonSchema result)
		{
			switch (schema)
			{
				case JsonBooleanSchema:
					result._nodes = new NativeArray<RuntimeJsonSchemaNode>(1, allocator,
						NativeArrayOptions.UninitializedMemory);
					result._properties = default;
					result._nodes[0] = RuntimeJsonSchemaNode.CreateBoolean();

					break;
				case JsonNumberSchema numberSchema:
					result._nodes = new NativeArray<RuntimeJsonSchemaNode>(1, allocator,
						NativeArrayOptions.UninitializedMemory);
					result._properties = default;
					result._nodes[0] =
						RuntimeJsonSchemaNode.CreateNumber(numberSchema.Options, numberSchema.Min, numberSchema.Max);

					break;
				case JsonStringSchema stringSchema:
					result._nodes = new NativeArray<RuntimeJsonSchemaNode>(1, allocator,
						NativeArrayOptions.UninitializedMemory);
					result._properties = default;
					result._nodes[0] = RuntimeJsonSchemaNode.CreateString(stringSchema.CanBeEmpty);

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

					result._nodes = shared.Nodes.ToArray(allocator);
					result._properties = shared.Properties.Length > 0 ? shared.Properties.ToArray(allocator) : default;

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

					result._nodes = shared.Nodes.ToArray(allocator);
					result._properties = shared.Properties.Length > 0 ? shared.Properties.ToArray(allocator) : default;

					if (entityNodeMap.IsCreated)
						ExtractMapping(entityNodeMap, ref shared, ref managed);

					shared.Dispose();
					managed.Dispose();

					break;
				case JsonReferenceSchema:
					throw new ArgumentException("Schema can't start with a reference to another schema.");
				default:
					result._nodes = new NativeArray<RuntimeJsonSchemaNode>(1, allocator,
						NativeArrayOptions.UninitializedMemory);
					result._properties = default;
					result._nodes[0] = RuntimeJsonSchemaNode.CreateNull();

					break;
			}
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
					runtimeSchema = RuntimeJsonSchemaNode.CreateString(stringNode.CanBeEmpty);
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

	#endregion // Managed Traversal

	#region Import Traversal

	public partial struct NativeJsonSchema
	{
		internal static unsafe void Traverse(NativeArray<byte> utf8String,
			ref ImportContext ctx)
		{
			using var refHashToByteRange = new NativeHashMap<int, RangeInt>(4, Allocator.TempJob);
			
			var job = new ParseJsonSchemaJob
			{
				DataPtr = (byte*)NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(utf8String),
				Length = utf8String.Length,
				Result = ctx.OperationResult,

				Nodes = ctx.Nodes,
				Properties = ctx.Properties,
				AnchorHashToNodeIndexMap = ctx.AnchorHashToNodeIndexMap,
				
				NodeIndexMap = ctx.NodeIndexMap,
				LocalIdToNodeIndexMap = ctx.LocalIdToNodeIndexMap,
				LocalIdToAnchorHashMap = ctx.LocalIdToAnchorHashMap,
				RefHashToByteRange = refHashToByteRange,
				ObjectHashToNodeIndexMap = ctx.ObjectHashToNodeIndexMap,
				
				LastUnresolvedId = ctx.LastUnresolvedId
			};
			
			job.RunByRef();
		}

		internal struct ImportContext : IDisposable
		{
			public NativeList<RuntimeJsonSchemaNode> Nodes;
			public NativeList<RuntimeJsonSchemaProperty> Properties;
			public NativeHashMap<int, int> AnchorHashToNodeIndexMap;
			
			public NativeHashMap<RuntimeJsonSchemaNode, int> NodeIndexMap;
			public NativeHashMap<int, int> LocalIdToNodeIndexMap;
			public NativeHashMap<int, int> LocalIdToAnchorHashMap;
			public NativeHashMap<FNV1aHash, int> ObjectHashToNodeIndexMap;
			
			public NativeReference<int> LastUnresolvedId;
			public NativeReference<JsonOperationResult> OperationResult;

			public ImportContext(int capacity, int mapCapacity, Allocator allocator)
			{
				Nodes = new NativeList<RuntimeJsonSchemaNode>(capacity, allocator);
				Properties = new NativeList<RuntimeJsonSchemaProperty>(capacity, allocator);
				AnchorHashToNodeIndexMap = new NativeHashMap<int, int>(mapCapacity, allocator);
				
				NodeIndexMap = new NativeHashMap<RuntimeJsonSchemaNode, int>(mapCapacity, allocator);
				LocalIdToNodeIndexMap = new NativeHashMap<int, int>(mapCapacity, allocator);
				LocalIdToAnchorHashMap = new NativeHashMap<int, int>(mapCapacity, allocator);
				ObjectHashToNodeIndexMap = new NativeHashMap<FNV1aHash, int>(mapCapacity, allocator);
				
				LastUnresolvedId = new NativeReference<int>(0, allocator);
				OperationResult = new NativeReference<JsonOperationResult>(allocator);
			}

			public void Dispose()
			{
				Nodes.Dispose();
				Properties.Dispose();
				AnchorHashToNodeIndexMap.Dispose();
				
				NodeIndexMap.Dispose();
				LocalIdToNodeIndexMap.Dispose();
				LocalIdToAnchorHashMap.Dispose();
				ObjectHashToNodeIndexMap.Dispose();
				
				LastUnresolvedId.Dispose();
				OperationResult.Dispose();
			}
		}
	}

	#endregion // Import Traversal
	
	#region Native Traversal

	public partial struct NativeJsonSchema
	{
		private static unsafe void Traverse(NativeArray<byte> utf8String,
			NativeList<RuntimeJsonSchemaNode> externalNodes,
			NativeList<RuntimeJsonSchemaProperty> externalProperties,
			NativeHashMap<int, int> externalHashToGlobalNodeIndexMap,
			Allocator allocator, out NativeJsonSchema result)
		{
			var operationResult = new NativeReference<JsonOperationResult>(Allocator.TempJob);
			var nodeIndexMap = new NativeHashMap<RuntimeJsonSchemaNode, int>(externalNodes.Length, Allocator.TempJob);
			var localIdToNodeIndexMap = new NativeHashMap<int, int>(4, Allocator.TempJob);
			var localIdToAnchorHash = new NativeHashMap<int, int>(4, Allocator.TempJob);
			var refHashToByteRange = new NativeHashMap<int, RangeInt>(4, Allocator.TempJob);
			var objectHashToNodeIndexMap = new NativeHashMap<FNV1aHash, int>(4, Allocator.TempJob);
			var lastUnresolvedId = new NativeReference<int>(0, Allocator.TempJob);

			try
			{
				for (var nodeIndex = externalNodes.Length - 1; nodeIndex >= 0; nodeIndex--)
					nodeIndexMap[externalNodes[nodeIndex]] = nodeIndex;

				var job = new ParseJsonSchemaJob
				{
					DataPtr = (byte*)NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(utf8String),
					Length = utf8String.Length,
					Result = operationResult,

					Nodes = externalNodes,
					Properties = externalProperties,
					AnchorHashToNodeIndexMap = externalHashToGlobalNodeIndexMap,
					
					NodeIndexMap = nodeIndexMap,
					LocalIdToNodeIndexMap = localIdToNodeIndexMap,
					LocalIdToAnchorHashMap = localIdToAnchorHash,
					RefHashToByteRange = refHashToByteRange,
					ObjectHashToNodeIndexMap = objectHashToNodeIndexMap,
					
					LastUnresolvedId = lastUnresolvedId,
				};

				job.RunByRef();

				var operationValue = operationResult.Value;
				
				if (operationValue.ErrorCode != JsonOperationError.None)
					throw new InvalidDataException(operationValue.ToFixedString((byte*)utf8String.GetUnsafeReadOnlyPtr(), utf8String.Length).ToString());
				
				result._nodes = job.Nodes.ToArray(allocator);
				result._properties = job.Properties.ToArray(allocator);
			}
			finally
			{
				operationResult.Dispose();
				nodeIndexMap.Dispose();
				localIdToNodeIndexMap.Dispose();
				localIdToAnchorHash.Dispose();
				refHashToByteRange.Dispose();
				objectHashToNodeIndexMap.Dispose();
			}
		}

		private static int StepNativeSchema(ref SharedContext sharedCtx, ref NativeContext nativeCtx)
		{
			if (nativeCtx.SourceNodes.Length > 0)
				return StepNativeNode(nativeCtx.SourceNodes.Length - 1, ref sharedCtx, ref nativeCtx);

			var nullNode = RuntimeJsonSchemaNode.Null;

			if (sharedCtx.NodeIndexMap.TryGetValue(nullNode, out var nodeIndex))
				return nodeIndex;

			nodeIndex = sharedCtx.Nodes.Length;
			sharedCtx.Nodes.Add(nullNode);
			sharedCtx.NodeIndexMap.Add(nullNode, nodeIndex);

			return nodeIndex;
		}

		private static int StepNativeNode(int sourceNodeIndex, ref SharedContext sharedCtx, ref NativeContext nativeCtx)
		{
			if (nativeCtx.SourceToDestinationMap.TryGetValue(sourceNodeIndex, out var destinationNodeIndex))
				return destinationNodeIndex;

			if (nativeCtx.LocalActiveStack.Contains(sourceNodeIndex))
			{
				if (nativeCtx.SourceNodeIndexToLocalIdMap.TryGetValue(sourceNodeIndex, out var localId) == false)
				{
					localId = sharedCtx.NextUnresolvedId--;
					nativeCtx.SourceNodeIndexToLocalIdMap.Add(sourceNodeIndex, localId);
				}
			}

			nativeCtx.LocalActiveStack.Add(sourceNodeIndex);

#if UNITY_6000_0_OR_NEWER
			ref readonly var sourceNode = ref nativeCtx.SourceNodes.UnsafeElementAt(sourceNodeIndex);
#else
			var sourceNode = nativeCtx.SourceNodes[sourceNodeIndex];
#endif
			RuntimeJsonSchemaNode destinationNode;

			switch (sourceNode.Type)
			{
				case JsonSchemaType.Boolean:
				case JsonSchemaType.Null:
				case JsonSchemaType.String:
				case JsonSchemaType.Number:
					destinationNode = sourceNode;
					break;
				case JsonSchemaType.Array:
					var elementIndex = StepNativeNode(sourceNode.ArrayElementSchemaIndex, ref sharedCtx, ref nativeCtx);
					destinationNode = RuntimeJsonSchemaNode.CreateArray(elementIndex, sourceNode.EnforceUniqueElements);
					break;
				case JsonSchemaType.Object:
					return StepNativeObject(sourceNodeIndex, ref sharedCtx, ref nativeCtx);
				default:
					destinationNode = RuntimeJsonSchemaNode.Null;
					break;
			}

			if (sharedCtx.NodeIndexMap.TryGetValue(destinationNode, out destinationNodeIndex) == false)
			{
				destinationNodeIndex = sharedCtx.Nodes.Length;
				sharedCtx.Nodes.Add(destinationNode);
				sharedCtx.NodeIndexMap.Add(destinationNode, destinationNodeIndex);
			}

			nativeCtx.LocalActiveStack.Remove(sourceNodeIndex);
			nativeCtx.SourceToDestinationMap.Add(sourceNodeIndex, destinationNodeIndex);

			if (nativeCtx.SourceNodeIndexToLocalIdMap.TryGetValue(sourceNodeIndex, out var resolvedLocalId))
				sharedCtx.LocalToNodeIndexMap.Add(resolvedLocalId, destinationNodeIndex);

			return destinationNodeIndex;
		}

		private static int StepNativeObject(int sourceNodeIndex, ref SharedContext sharedCtx,
			ref NativeContext nativeCtx)
		{
#if UNITY_6000_0_OR_NEWER
			ref readonly var sourceNode = ref nativeCtx.SourceNodes.UnsafeElementAt(sourceNodeIndex);
#else
			var sourceNode = nativeCtx.SourceNodes[sourceNodeIndex];
#endif
			var hash = FNV1aHash.Default;

			var totalPropertyCount = sourceNode.RequiredPropertiesCount + sourceNode.OptionalPropertiesCount;
			var localProperties = new NativeArray<RuntimeJsonSchemaProperty>(totalPropertyCount, Allocator.Temp,
				NativeArrayOptions.UninitializedMemory);

			var destinationPropertyCount = sharedCtx.Properties.Length;
			var localIndex = 0;

			var requiredEnd = sourceNode.PropertiesStartIndex + sourceNode.RequiredPropertiesCount;
			for (var propertyIndex = sourceNode.PropertiesStartIndex;
			     propertyIndex < requiredEnd;
			     propertyIndex++)
			{
				var sourceProperty = nativeCtx.SourceProperties[propertyIndex];
				var childDestinationIndex = StepNativeNode(sourceProperty.NodeIndex, ref sharedCtx, ref nativeCtx);

				var destinationProperty =
					new RuntimeJsonSchemaProperty(sourceProperty.GetHashCode(), childDestinationIndex);
				localProperties[localIndex++] = destinationProperty;

				hash.Combine(destinationProperty.GetHashCode());
				hash.Combine(destinationProperty.NodeIndex);
			}

			hash.Combine(sourceNode.RequiredPropertiesCount);
			hash.Combine(sourceNode.OptionalPropertiesCount);
			hash.Combine(sourceNode.AllowAdditionalProperties ? 1 : -1);

			if (destinationPropertyCount == sharedCtx.Properties.Length &&
			    sharedCtx.ObjectIndexMap.TryGetValue(hash, out var destinationIndex))
				localProperties.Dispose();
			else
			{
				var propertyIndex = sharedCtx.Properties.Length;
				sharedCtx.Properties.AddRange(localProperties);

				destinationIndex = sharedCtx.Nodes.Length;
				var destinationNode = RuntimeJsonSchemaNode.CreateObject(propertyIndex,
					sourceNode.RequiredPropertiesCount,
					sourceNode.OptionalPropertiesCount,
					sourceNode.AllowAdditionalProperties);

				sharedCtx.Nodes.Add(destinationNode);
				sharedCtx.ObjectIndexMap.Add(hash, destinationIndex);

				localProperties.Dispose();
			}

			nativeCtx.LocalActiveStack.Remove(sourceNodeIndex);
			nativeCtx.SourceToDestinationMap.Add(sourceNodeIndex, localIndex);

			if (nativeCtx.SourceNodeIndexToLocalIdMap.TryGetValue(sourceNodeIndex, out var resolvedNodeIndex))
				sharedCtx.LocalToNodeIndexMap.Add(resolvedNodeIndex, localIndex);

			return destinationIndex;
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct NativeContext : IDisposable
		{
			public NativeArray<RuntimeJsonSchemaNode>.ReadOnly SourceNodes;
			public NativeArray<RuntimeJsonSchemaProperty>.ReadOnly SourceProperties;
			public NativeHashMap<int, int> SourceToDestinationMap;
			public NativeHashMap<int, int> SourceNodeIndexToLocalIdMap;
			public NativeHashSet<int> LocalActiveStack;

			public NativeContext(int mapCapacity,
				in NativeArray<RuntimeJsonSchemaNode>.ReadOnly nodes,
				in NativeArray<RuntimeJsonSchemaProperty>.ReadOnly properties,
				Allocator allocator = Allocator.Temp)
			{
				SourceNodes = nodes;
				SourceProperties = properties;

				SourceToDestinationMap = new NativeHashMap<int, int>(mapCapacity, allocator);
				SourceNodeIndexToLocalIdMap = new NativeHashMap<int, int>(mapCapacity, allocator);
				LocalActiveStack = new NativeHashSet<int>(mapCapacity, allocator);
			}

			public void Dispose()
			{
				SourceToDestinationMap.Dispose();
				SourceNodeIndexToLocalIdMap.Dispose();
				LocalActiveStack.Dispose();
			}
		}
	}

	#endregion
}