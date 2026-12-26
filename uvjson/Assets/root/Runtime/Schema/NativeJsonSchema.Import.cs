using System;
using Saesentsessis.Json.Schema.Compiler;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEngine;

namespace Saesentsessis.Json.Schema
{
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
				Keys = ctx.Keys,
				AnchorHashToNodeIndexMap = ctx.AnchorHashToNodeIndexMap,
				
				Tables = (SchemaCompilerTables*)UnsafeUtility.AddressOf(ref ctx.Tables),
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
			public NativeList<byte> Keys;
			public SchemaCompilerTables Tables;
			public NativeHashMap<int, int> AnchorHashToNodeIndexMap;
			
			public NativeHashMap<int, int> LocalIdToNodeIndexMap;
			public NativeHashMap<int, int> LocalIdToAnchorHashMap;
			public NativeHashMap<FNV1aHash, int> ObjectHashToNodeIndexMap;
			
			public NativeReference<int> LastUnresolvedId;
			public NativeReference<JsonOperationResult> OperationResult;

			public ImportContext(int capacity, int mapCapacity, Allocator allocator)
			{
				Nodes = new NativeList<RuntimeJsonSchemaNode>(capacity, allocator);
				Properties = new NativeList<RuntimeJsonSchemaProperty>(capacity, allocator);
				Keys = new NativeList<byte>(capacity, allocator);
				Tables = new SchemaCompilerTables(capacity, mapCapacity, allocator);
				AnchorHashToNodeIndexMap = new NativeHashMap<int, int>(mapCapacity, allocator);
				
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
				Keys.Dispose();
				Tables.Dispose();
				AnchorHashToNodeIndexMap.Dispose();
				
				LocalIdToNodeIndexMap.Dispose();
				LocalIdToAnchorHashMap.Dispose();
				ObjectHashToNodeIndexMap.Dispose();
				
				LastUnresolvedId.Dispose();
				OperationResult.Dispose();
			}
		}
	}

	#endregion // Import Traversal
}