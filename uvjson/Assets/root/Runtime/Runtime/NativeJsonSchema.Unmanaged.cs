using System;
using System.IO;
using System.Runtime.InteropServices;
using Saesentsessis.Json.Schema.Jobs;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Runtime
{
	#region Native Traversal

	public partial struct NativeJsonSchema
	{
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