using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Jobs;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using Unity.Jobs;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>The jobs for one document pass everything they are given on to <see cref="JsonValidator"/>.</summary>
	public class JobTests
	{
		[TestCase("{\"a\":1}", JsonValidationOptions.None, JsonOperationError.None)]
		[TestCase("{\"a\":\"1\"}", JsonValidationOptions.None, JsonOperationError.ValueIsNotANumber)]
		[TestCase(" ", JsonValidationOptions.None, JsonOperationError.EmptyStream)]
		[TestCase(" ", JsonValidationOptions.AllowEmpty, JsonOperationError.None)]
		public void SchemaJobs_UseTheirSchemaAndOptions(string json, JsonValidationOptions options, JsonOperationError expected)
		{
			using var schema = TestUtils.CompileSchema("{ \"a\": #number }");
			CheckSchemaJobs(json, schema.AsView(), options, expected);
		}

		[TestCase("{\"a\":1,\"a\":2}", JsonValidationOptions.None, JsonOperationError.None)]
		[TestCase("{\"a\":1,\"a\":2}", JsonValidationOptions.RejectDuplicateKeys, JsonOperationError.DuplicateObjectKey)]
		[TestCase("[1,]", JsonValidationOptions.None, JsonOperationError.InvalidValueToken)]
		[TestCase(" ", JsonValidationOptions.None, JsonOperationError.EmptyStream)]
		[TestCase(" ", JsonValidationOptions.AllowEmpty, JsonOperationError.None)]
		public unsafe void PlainJobs_UseTheirOptions(string json, JsonValidationOptions options, JsonOperationError expected)
		{
			using var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.TempJob);
			using var result = new NativeReference<JsonOperationResult>(Allocator.TempJob);
			var utf8 = Encoding.UTF8.GetBytes(json);

			fixed (byte* bytes = utf8)
			fixed (char* chars = json)
			{
				new ValidateJsonUtf8Job { DataPtr = bytes, Length = utf8.Length, Options = options, Context = context, Result = result }.Schedule().Complete();
				Assert.AreEqual(expected, result.Value.ErrorCode);

				new ValidateJsonUtf16Job { DataPtr = chars, Length = json.Length, Options = options, Context = context, Result = result }.Schedule().Complete();
				Assert.AreEqual(expected, result.Value.ErrorCode);
			}
		}

		private static unsafe void CheckSchemaJobs(string json, JsonSchemaView schema, JsonValidationOptions options, JsonOperationError expected)
		{
			using var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.TempJob);
			using var result = new NativeReference<JsonOperationResult>(Allocator.TempJob);
			var utf8 = Encoding.UTF8.GetBytes(json);

			fixed (byte* bytes = utf8)
			fixed (char* chars = json)
			{
				new ValidateJsonSchemaUtf8Job { DataPtr = bytes, Length = utf8.Length, Schema = schema, Options = options, Context = context, Result = result }
					.Schedule().Complete();
				Assert.AreEqual(expected, result.Value.ErrorCode);

				new ValidateJsonSchemaUtf16Job { DataPtr = chars, Length = json.Length, Schema = schema, Options = options, Context = context, Result = result }
					.Schedule().Complete();
				Assert.AreEqual(expected, result.Value.ErrorCode);
			}
		}
	}
}
