using System.IO;
using Saesentsessis.Json.Schema.Compiler;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEngine;

namespace Saesentsessis.Json.Schema
{
	#region Native Traversal

	public partial struct NativeJsonSchema
	{
		internal NativeJsonSchema(NativeArray<byte> utf8String,
			NativeList<RuntimeJsonSchemaNode> externalNodes,
			NativeList<RuntimeJsonSchemaProperty> externalProperties,
			NativeList<byte> externalKeys,
			NativeHashMap<int, int> externalHashToGlobalNodeIndexMap,
			Allocator allocator)
		{
			_nodes = default;
			_properties = default;
			_keys = default;

			Traverse(utf8String, externalNodes, externalProperties, externalKeys, externalHashToGlobalNodeIndexMap,
				allocator, out this);
		}
		
		private static unsafe void Traverse(NativeArray<byte> utf8String,
			NativeList<RuntimeJsonSchemaNode> externalNodes,
			NativeList<RuntimeJsonSchemaProperty> externalProperties,
			NativeList<byte> externalKeys,
			NativeHashMap<int, int> externalHashToGlobalNodeIndexMap,
			Allocator allocator, out NativeJsonSchema result)
		{
			var operationResult = new NativeReference<JsonOperationResult>(Allocator.TempJob);
			var tables = new SchemaCompilerTables(16, externalNodes.Length, Allocator.TempJob);
			var localIdToNodeIndexMap = new NativeHashMap<int, int>(4, Allocator.TempJob);
			var localIdToAnchorHash = new NativeHashMap<int, int>(4, Allocator.TempJob);
			var refHashToByteRange = new NativeHashMap<int, RangeInt>(4, Allocator.TempJob);
			var objectHashToNodeIndexMap = new NativeHashMap<FNV1aHash, int>(4, Allocator.TempJob);
			var lastUnresolvedId = new NativeReference<int>(0, Allocator.TempJob);

			try
			{
				tables.AddNodes(in externalNodes);

				var job = new ParseJsonSchemaJob
				{
					DataPtr = (byte*)NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(utf8String),
					Length = utf8String.Length,
					Result = operationResult,

					Nodes = externalNodes,
					Properties = externalProperties,
					Keys = externalKeys,
					AnchorHashToNodeIndexMap = externalHashToGlobalNodeIndexMap,
					
					Tables = &tables,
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
				
				// Copies: the lists are the caller's, whose next schema is compiled into them too
				using var properties = new NativeArray<RuntimeJsonSchemaProperty>(job.Properties.AsArray(), Allocator.TempJob);
				using var keys = SchemaTextCompactor.CompactKeys(properties, job.Keys.AsArray(), Allocator.TempJob);

				result = new NativeJsonSchema(job.Nodes.AsArray(), in properties, in keys, allocator);
			}
			finally
			{
				operationResult.Dispose();
				tables.Dispose();
				localIdToNodeIndexMap.Dispose();
				localIdToAnchorHash.Dispose();
				refHashToByteRange.Dispose();
				objectHashToNodeIndexMap.Dispose();
				lastUnresolvedId.Dispose();
			}
		}
	}

	#endregion
}