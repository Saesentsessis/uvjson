using System;
using Saesentsessis.Json.Schema.Compiler;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Json.Schema
{
	#region Import Traversal

	public partial struct NativeJsonSchema
	{
		internal static unsafe void Traverse(NativeArray<byte> utf8, ref ImportContext context)
		{
			Traverse((byte*)NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(utf8), utf8.Length, ref context);
		}

		/// <summary>Compiles a file into the context, after those that are in it already.</summary>
		internal static unsafe void Traverse(byte* utf8, int length, ref ImportContext context)
		{
			fixed (SchemaCompilerTables* tables = &context.Tables)
			{
				var job = new ParseJsonSchemaJob
				{
					DataPtr = utf8,
					Length = length,
					Result = context.OperationResult,

					Nodes = context.Nodes,
					Properties = context.Properties,
					Keys = context.Keys,
					Names = context.Names,

					Tables = tables,
					ObjectHashToNodeIndexMap = context.ObjectHashToNodeIndexMap
				};

				ParseJsonSchemaJob.Run(ref job);
			}
		}

		internal struct ImportContext : IDisposable
		{
			public NativeList<RuntimeJsonSchemaNode> Nodes;
			public NativeList<RuntimeJsonSchemaProperty> Properties;
			public NativeList<byte> Keys;
			public SchemaCompilerTables Tables;

			/// <summary>The text of the names in <see cref="SchemaCompilerTables.Names"/>.</summary>
			public NativeList<byte> Names;

			public NativeHashMap<FNV1aHash, int> ObjectHashToNodeIndexMap;
			
			public NativeReference<JsonOperationResult> OperationResult;

			public ImportContext(int capacity, int mapCapacity, Allocator allocator)
			{
				Nodes = new NativeList<RuntimeJsonSchemaNode>(capacity, allocator);
				Properties = new NativeList<RuntimeJsonSchemaProperty>(capacity, allocator);
				Keys = new NativeList<byte>(capacity, allocator);
				Tables = new SchemaCompilerTables(capacity, mapCapacity, allocator);
				Names = new NativeList<byte>(32, allocator);
				ObjectHashToNodeIndexMap = new NativeHashMap<FNV1aHash, int>(mapCapacity, allocator);
				
				OperationResult = new NativeReference<JsonOperationResult>(allocator);
			}

			/// <summary>Names belong to one file, so the next one starts without any.</summary>
			public void ClearNames()
			{
				Tables.Names.Clear();
				Names.Clear();
			}

			public void Dispose()
			{
				Nodes.Dispose();
				Properties.Dispose();
				Keys.Dispose();
				Tables.Dispose();
				Names.Dispose();
				ObjectHashToNodeIndexMap.Dispose();
				
				OperationResult.Dispose();
			}
		}
	}

	#endregion // Import Traversal
}