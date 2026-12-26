using System;
using Saesentsessis.Json.Schema.Results;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Json.Schema.Validation
{
	// Managed forwarders: pin a span or unwrap a NativeReference context, then call the Burst entry points.
	public static unsafe partial class JsonValidator
	{
		#region Spans

		public static void ValidateUtf8(ReadOnlySpan<byte> utf8, JsonValidationOptions options,
			ref JsonValidationContext context, out JsonOperationResult result)
		{
			fixed (byte* data = utf8)
				ValidateUtf8(data, utf8.Length, options, ref context, out result);
		}

		public static void ValidateUtf16(ReadOnlySpan<char> utf16, JsonValidationOptions options,
			ref JsonValidationContext context, out JsonOperationResult result)
		{
			fixed (char* data = utf16)
				ValidateUtf16((ushort*)data, utf16.Length, options, ref context, out result);
		}

		public static void ValidateSchemaUtf8(ReadOnlySpan<byte> utf8, in JsonSchemaView schema,
			JsonValidationOptions options, ref JsonValidationContext context, out JsonOperationResult result)
		{
			fixed (byte* data = utf8)
				ValidateSchemaUtf8(data, utf8.Length, schema, options, ref context, out result);
		}

		public static void ValidateSchemaUtf16(ReadOnlySpan<char> utf16, in JsonSchemaView schema,
			JsonValidationOptions options, ref JsonValidationContext context, out JsonOperationResult result)
		{
			fixed (char* data = utf16)
				ValidateSchemaUtf16((ushort*)data, utf16.Length, schema, options, ref context, out result);
		}

		#endregion

		#region NativeReference context

		public static void ValidateUtf8(byte* data, int length, JsonValidationOptions options,
			NativeReference<JsonValidationContext> context, out JsonOperationResult result)
		{
			ValidateUtf8(data, length, options, ref AsRef(context), out result);
		}

		public static void ValidateUtf16(ushort* data, int length, JsonValidationOptions options,
			NativeReference<JsonValidationContext> context, out JsonOperationResult result)
		{
			ValidateUtf16(data, length, options, ref AsRef(context), out result);
		}

		public static void ValidateSchemaUtf8(byte* data, int length, in JsonSchemaView schema,
			JsonValidationOptions options, NativeReference<JsonValidationContext> context,
			out JsonOperationResult result)
		{
			ValidateSchemaUtf8(data, length, schema, options, ref AsRef(context), out result);
		}

		public static void ValidateSchemaUtf16(ushort* data, int length, in JsonSchemaView schema,
			JsonValidationOptions options, NativeReference<JsonValidationContext> context,
			out JsonOperationResult result)
		{
			ValidateSchemaUtf16(data, length, schema, options, ref AsRef(context), out result);
		}

		public static void ValidateUtf8(ReadOnlySpan<byte> utf8, JsonValidationOptions options,
			NativeReference<JsonValidationContext> context, out JsonOperationResult result)
		{
			ValidateUtf8(utf8, options, ref AsRef(context), out result);
		}

		public static void ValidateUtf16(ReadOnlySpan<char> utf16, JsonValidationOptions options,
			NativeReference<JsonValidationContext> context, out JsonOperationResult result)
		{
			ValidateUtf16(utf16, options, ref AsRef(context), out result);
		}

		public static void ValidateSchemaUtf8(ReadOnlySpan<byte> utf8, in JsonSchemaView schema,
			JsonValidationOptions options, NativeReference<JsonValidationContext> context,
			out JsonOperationResult result)
		{
			ValidateSchemaUtf8(utf8, schema, options, ref AsRef(context), out result);
		}

		public static void ValidateSchemaUtf16(ReadOnlySpan<char> utf16, in JsonSchemaView schema,
			JsonValidationOptions options, NativeReference<JsonValidationContext> context,
			out JsonOperationResult result)
		{
			ValidateSchemaUtf16(utf16, schema, options, ref AsRef(context), out result);
		}

		private static ref JsonValidationContext AsRef(NativeReference<JsonValidationContext> context)
		{
			return ref UnsafeUtility.AsRef<JsonValidationContext>(context.GetUnsafePtr());
		}

		#endregion
	}
}
