using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Compiler;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Editor.Json.Schema.Importing
{
	/// <summary>Puts a compiled schema into the asset that holds it. The layout is described in <see cref="JsonSchemaDataBlob"/>.</summary>
	internal static class JsonSchemaDataBlobWriter
	{
		public static unsafe void Write(in NativeJsonSchema.ImportContext context, JsonSchemaDataBlob blob)
		{
			var nodes = context.Nodes.AsArray();
			var properties = context.Properties.AsArray();
			using var keys = SchemaTextCompactor.CompactKeys(properties, context.Keys.AsArray(), Allocator.TempJob);

			var header = new JsonSchemaDataBlob.Header
			{
				NodeCount = nodes.Length,
				PropertyCount = properties.Length,
				KeyByteCount = keys.Length,
				Format = JsonSchemaDataBlob.Header.CurrentFormat
			};

			var data = new byte[header.ByteSize];

			fixed (byte* dataPtr = data)
			{
				*(JsonSchemaDataBlob.Header*)dataPtr = header;
				var currentPtr = dataPtr + UnsafeUtility.SizeOf<JsonSchemaDataBlob.Header>();

				currentPtr = Append(currentPtr, in nodes);
				currentPtr = Append(currentPtr, in properties);
				Append(currentPtr, in keys);
			}

			blob.InjectData(data);
		}

		private static unsafe byte* Append<T>(byte* destination, in NativeArray<T> source) where T : unmanaged
		{
			var byteSize = (long)source.Length * UnsafeUtility.SizeOf<T>();

			if (byteSize > 0)
				UnsafeUtility.MemCpy(destination, source.GetUnsafeReadOnlyPtr(), byteSize);

			return destination + byteSize;
		}
	}
}
