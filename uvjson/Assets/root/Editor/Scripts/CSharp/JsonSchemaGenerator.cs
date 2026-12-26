using System;
using System.Collections.Generic;
using System.Text;
using Saesentsessis.Editor.Json.Schema.Importing;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Compiler;
using Saesentsessis.Json.Schema.Results;
using Unity.Collections;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema.CSharp
{
	/// <summary>From a C# type to the text of its schema, and from there to an asset.</summary>
	internal static class JsonSchemaGenerator
	{
		/// <param name="errors">Gets every problem that keeps the type from having a schema.</param>
		public static bool TryWriteText(Type type, List<string> errors, out string text)
		{
			text = JsonUtilityTypeReader.TryRead(type, errors, out var root) ? JsonSchemaTextWriter.Write(root) : null;

			return text != null;
		}

		/// <summary>Compiles the text into native memory. Dispose the result.</summary>
		public static bool TryCompile(string text, List<string> errors, Allocator allocator, out NativeJsonSchema schema)
		{
			schema = default;
			var context = new NativeJsonSchema.ImportContext(32, 32, Allocator.TempJob);

			try
			{
				if (TryCompile(text, errors, ref context) == false)
					return false;

				var properties = context.Properties.AsArray();
				using var keys = SchemaTextCompactor.CompactKeys(properties, context.Keys.AsArray(), Allocator.TempJob);
				schema = new NativeJsonSchema(context.Nodes.AsArray(), in properties, in keys, allocator);

				return true;
			}
			finally
			{
				context.Dispose();
			}
		}

		/// <summary>Compiles the text into a new asset that isn't saved anywhere.</summary>
		public static bool TryCompile(string text, List<string> errors, out JsonSchemaDataBlob blob)
		{
			blob = null;
			var context = new NativeJsonSchema.ImportContext(32, 32, Allocator.TempJob);

			try
			{
				if (TryCompile(text, errors, ref context) == false)
					return false;

				blob = ScriptableObject.CreateInstance<JsonSchemaDataBlob>();
				JsonSchemaDataBlobWriter.Write(in context, blob);

				return true;
			}
			finally
			{
				context.Dispose();
			}
		}

		private static bool TryCompile(string text, List<string> errors, ref NativeJsonSchema.ImportContext context)
		{
			var bytes = Encoding.UTF8.GetBytes(text);
			using var utf8 = new NativeArray<byte>(bytes, Allocator.TempJob);

			NativeJsonSchema.Traverse(utf8, ref context);
			var result = context.OperationResult.Value;

			if (result.ErrorCode == JsonOperationError.None)
				return true;

			errors.Add($"The generated schema doesn't compile, which is a bug in uvjson. {result.ToString(bytes)}\n{text}");
			return false;
		}
	}
}
