using System;
using System.Runtime.InteropServices;
using Unity.Collections;

namespace Saesentsessis.Json.Schema.Authoring
{
	// Copies an already compiled schema, an imported .uvjsonschema, into the one being compiled
	internal static partial class JsonSchemaNodeCompiler
	{
		private static int StepNativeNode(int sourceNodeIndex, ref SharedContext sharedCtx, ref NativeContext nativeCtx)
		{
			if (nativeCtx.SourceToDestinationMap.TryGetValue(sourceNodeIndex, out var destinationNodeIndex))
				return destinationNodeIndex;

			// Inside itself: it has an id until its index is known
			if (nativeCtx.LocalActiveStack.Add(sourceNodeIndex) == false)
			{
				if (nativeCtx.SourceNodeIndexToLocalIdMap.TryGetValue(sourceNodeIndex, out var localId) == false)
				{
					localId = sharedCtx.NextUnresolvedId--;
					nativeCtx.SourceNodeIndexToLocalIdMap.Add(sourceNodeIndex, localId);
				}

				return localId;
			}

			var sourceNode = nativeCtx.SourceNodes[sourceNodeIndex];

			switch (sourceNode.Type)
			{
				case JsonSchemaType.Object:
					destinationNodeIndex = StepNativeObject(sourceNode, ref sharedCtx, ref nativeCtx);
					break;
				case JsonSchemaType.Array:
					var elementIndex = StepNativeNode(sourceNode.ArrayElementSchemaIndex, ref sharedCtx, ref nativeCtx);

					destinationNodeIndex = GetOrAddNode(RuntimeJsonSchemaNode.CreateArray(elementIndex,
						sourceNode.EnforceUniqueElements, sourceNode.UniquePropertyIndex).WithNullable(sourceNode.IsNullable),
						ref sharedCtx);
					break;
				default:
					destinationNodeIndex = GetOrAddNode(sourceNode, ref sharedCtx);
					break;
			}

			nativeCtx.LocalActiveStack.Remove(sourceNodeIndex);
			nativeCtx.SourceToDestinationMap.Add(sourceNodeIndex, destinationNodeIndex);

			if (nativeCtx.SourceNodeIndexToLocalIdMap.TryGetValue(sourceNodeIndex, out var resolvedLocalId))
				sharedCtx.LocalToNodeIndexMap.Add(resolvedLocalId, destinationNodeIndex);

			return destinationNodeIndex;
		}

		// Keeps the order of the properties: UniquePropertyIndex counts from the first one
		private static int StepNativeObject(in RuntimeJsonSchemaNode sourceNode, ref SharedContext sharedCtx,
			ref NativeContext nativeCtx)
		{
			var propertyCount = sourceNode.RequiredPropertiesCount + sourceNode.OptionalPropertiesCount;
			var localProperties = new NativeArray<RuntimeJsonSchemaProperty>(propertyCount, Allocator.Temp,
				NativeArrayOptions.UninitializedMemory);

			for (var i = 0; i < propertyCount; i++)
			{
				var sourceProperty = nativeCtx.SourceProperties[sourceNode.PropertiesStartIndex + i];
				var nodeIndex = StepNativeNode(sourceProperty.NodeIndex, ref sharedCtx, ref nativeCtx);
				var key = nativeCtx.SourceKeys.AsReadOnlySpan().Slice(sourceProperty.KeyOffset, sourceProperty.KeyLength);

				localProperties[i] = sharedCtx.KeyTable.CreateProperty(ref sharedCtx.Keys, key, nodeIndex);
			}

			var destinationNodeIndex = GetOrAddObject(localProperties, sourceNode.RequiredPropertiesCount,
				sourceNode.OptionalPropertiesCount, sourceNode.AllowAdditionalProperties, sourceNode.IsNullable, ref sharedCtx);

			localProperties.Dispose();
			return destinationNodeIndex;
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct NativeContext : IDisposable
		{
			public NativeArray<RuntimeJsonSchemaNode>.ReadOnly SourceNodes;
			public NativeArray<RuntimeJsonSchemaProperty>.ReadOnly SourceProperties;
			public NativeArray<byte>.ReadOnly SourceKeys;
			public NativeHashMap<int, int> SourceToDestinationMap;
			public NativeHashMap<int, int> SourceNodeIndexToLocalIdMap;
			public NativeHashSet<int> LocalActiveStack;

			public NativeContext(int mapCapacity,
				in NativeArray<RuntimeJsonSchemaNode>.ReadOnly nodes,
				in NativeArray<RuntimeJsonSchemaProperty>.ReadOnly properties,
				in NativeArray<byte>.ReadOnly keys,
				Allocator allocator = Allocator.Temp)
			{
				SourceNodes = nodes;
				SourceProperties = properties;
				SourceKeys = keys;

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
