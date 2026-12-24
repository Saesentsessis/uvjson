using System.IO;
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
	}

	#endregion
}