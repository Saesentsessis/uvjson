using System;
using System.Runtime.InteropServices;
using Saesentsessis.Json.Schema.Runtime;
using Unity.Collections;
#if UNITY_6000_0_OR_NEWER
using Unity.Collections.LowLevel.Unsafe;
#endif

namespace Saesentsessis.Json.Schema.Authoring
{
	// Copies an already compiled schema into the one being compiled
	internal static partial class JsonSchemaNodeCompiler
	{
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
}
