using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Jobs;
using Saesentsessis.Json.Schema.Runtime;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// Behaviour of the <see cref="JsonValidator"/> entry points themselves: context, schema view, depth limit,
	/// options, result writing and the overloads. Validation rules are covered by <see cref="SchemaValidationTwinTests"/>.
	/// </summary>
	public class JsonValidatorTests
	{
		[Test]
		public void DefaultContext_FailsWithInvalidContext()
		{
			var context = default(JsonValidationContext);

			JsonValidator.ValidateUtf8(Utf8("[]"), JsonValidationOptions.None, ref context, out var utf8);
			JsonValidator.ValidateUtf16("[]", JsonValidationOptions.None, ref context, out var utf16);

			using var schema = TestUtils.CompileSchema("[ #number ]");
			JsonValidator.ValidateSchemaUtf8(Utf8("[]"), schema.AsView(), JsonValidationOptions.None, ref context,
				out var schemaUtf8);

			foreach (var result in new[] { utf8, utf16, schemaUtf8 })
			{
				Assert.AreEqual(JsonOperationError.InvalidContext, result.ErrorCode);
				Assert.IsTrue(result.IsResourceError);
			}
		}

		[Test]
		public void DefaultSchemaView_FailsWithInvalidSchemaView()
		{
			var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Temp);

			JsonValidator.ValidateSchemaUtf8(Utf8("[]"), default, JsonValidationOptions.None, ref context, out var utf8);
			JsonValidator.ValidateSchemaUtf16("[]", default, JsonValidationOptions.None, ref context, out var utf16);

			Assert.AreEqual(JsonOperationError.InvalidSchemaView, utf8.ErrorCode);
			Assert.AreEqual(JsonOperationError.InvalidSchemaView, utf16.ErrorCode);
			Assert.IsTrue(utf8.IsResourceError);
		}

		// Depth counts every value: in [[1]] the outer array is 1, the inner array 2 and the number 3.
		[TestCase(3, JsonOperationError.None)]
		[TestCase(2, JsonOperationError.ScopeDepthLimitExceeded)]
		[TestCase(1, JsonOperationError.ScopeDepthLimitExceeded)]
		public void MaxDepth_IsTheDeepestAcceptedValue(int maxDepth, JsonOperationError expected)
		{
			var context = new JsonValidationContext(maxDepth, Allocator.Temp);
			using var schema = TestUtils.CompileSchema("[ [ #number ] ]");

			JsonValidator.ValidateUtf8(Utf8("[[1]]"), JsonValidationOptions.None, ref context, out var utf8);
			JsonValidator.ValidateUtf16("[[1]]", JsonValidationOptions.None, ref context, out var utf16);
			JsonValidator.ValidateSchemaUtf8(Utf8("[[1]]"), schema.AsView(), JsonValidationOptions.None, ref context,
				out var schemaUtf8);
			JsonValidator.ValidateSchemaUtf16("[[1]]", schema.AsView(), JsonValidationOptions.None, ref context,
				out var schemaUtf16);

			Assert.AreEqual(expected, utf8.ErrorCode, "UTF-8");
			Assert.AreEqual(expected, utf16.ErrorCode, "UTF-16");
			Assert.AreEqual(expected, schemaUtf8.ErrorCode, "Schema UTF-8");
			Assert.AreEqual(expected, schemaUtf16.ErrorCode, "Schema UTF-16");

			if (expected != JsonOperationError.None)
				Assert.IsTrue(utf8.IsResourceError);
		}

		[TestCase("", JsonValidationOptions.None, JsonOperationError.EmptyStream)]
		[TestCase(" \r\n\t", JsonValidationOptions.None, JsonOperationError.EmptyStream)]
		[TestCase("", JsonValidationOptions.AllowEmpty, JsonOperationError.None)]
		[TestCase(" \r\n\t", JsonValidationOptions.AllowEmpty, JsonOperationError.None)]
		public void AllowEmpty_Option(string json, JsonValidationOptions options, JsonOperationError expected)
		{
			var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Temp);
			using var schema = TestUtils.CompileSchema("#number");

			JsonValidator.ValidateUtf8(Utf8(json), options, ref context, out var utf8);
			JsonValidator.ValidateUtf16(json, options, ref context, out var utf16);
			JsonValidator.ValidateSchemaUtf8(Utf8(json), schema.AsView(), options, ref context, out var schemaUtf8);
			JsonValidator.ValidateSchemaUtf16(json, schema.AsView(), options, ref context, out var schemaUtf16);

			Assert.AreEqual(expected, utf8.ErrorCode, "UTF-8");
			Assert.AreEqual(expected, utf16.ErrorCode, "UTF-16");
			Assert.AreEqual(expected, schemaUtf8.ErrorCode, "Schema UTF-8");
			Assert.AreEqual(expected, schemaUtf16.ErrorCode, "Schema UTF-16");
		}

		[Test]
		public void KeyWithoutColonAtEndOfInput_ReportsExpectedColon()
		{
			var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Temp);
			using var schema = TestUtils.CompileSchema("{ \"a\": #number }");

			JsonValidator.ValidateSchemaUtf8(Utf8("{\"a\""), schema.AsView(), JsonValidationOptions.None, ref context,
				out var utf8);
			JsonValidator.ValidateSchemaUtf16("{\"a\"", schema.AsView(), JsonValidationOptions.None, ref context,
				out var utf16);

			Assert.AreEqual(JsonOperationError.ExpectedColon, utf8.ErrorCode);
			Assert.AreEqual(JsonOperationError.ExpectedColon, utf16.ErrorCode);
		}

		[Test]
		public unsafe void Job_OverwritesAStaleResult()
		{
			var bytes = Utf8("[1, 2]");
			using var result = new NativeReference<JsonOperationResult>(Allocator.TempJob);
			JsonOperationResult.EmptyStream(0, out *(JsonOperationResult*)result.GetUnsafePtr());

			fixed (byte* data = bytes)
			{
				var job = new ValidateJsonUtf8Job
				{
					DataPtr = data, Length = bytes.Length, Result = result,
					Context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.TempJob)
				};
				job.RunByRef();
			}

			Assert.AreEqual(JsonOperationError.None, result.Value.ErrorCode);
		}

		[Test]
		public unsafe void NativeReferenceContext_MatchesRefContext()
		{
			var bytes = Utf8("{\"a\": [1, 2, {\"b\": null}]}");
			var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Temp);
			using var contextReference = new NativeReference<JsonValidationContext>(context, Allocator.TempJob);
			using var schema = TestUtils.CompileSchema("#flexible { \"a\": [ #flexible {} ] }");

			JsonValidator.ValidateUtf8(bytes, JsonValidationOptions.None, contextReference, out var byReference);
			JsonValidator.ValidateUtf8(bytes, JsonValidationOptions.None, ref context, out var byRef);

			fixed (byte* data = bytes)
			{
				JsonValidator.ValidateSchemaUtf8(data, bytes.Length, schema.AsView(), JsonValidationOptions.None,
					contextReference, out var schemaByReference);
				JsonValidator.ValidateSchemaUtf8(data, bytes.Length, schema.AsView(), JsonValidationOptions.None,
					ref context, out var schemaByRef);

				Assert.AreEqual(schemaByRef.ErrorCode, schemaByReference.ErrorCode);
			}

			Assert.AreEqual(JsonOperationError.None, byRef.ErrorCode);
			Assert.AreEqual(byRef.ErrorCode, byReference.ErrorCode);
		}

		[Test]
		public unsafe void NegativeLengthOrNullData_FailsWithInvalidArguments()
		{
			var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Temp);
			using var schema = TestUtils.CompileSchema("#number");
			var view = schema.AsView();
			var bytes = Utf8("1");

			fixed (byte* data = bytes)
			{
				JsonValidator.ValidateUtf8(data, -1, JsonValidationOptions.None, ref context, out var negative);
				JsonValidator.ValidateSchemaUtf8(data, -1, view, JsonValidationOptions.None, ref context,
					out var schemaNegative);

				Assert.AreEqual(JsonOperationError.InvalidArguments, negative.ErrorCode);
				Assert.AreEqual(JsonOperationError.InvalidArguments, schemaNegative.ErrorCode);
				Assert.IsTrue(negative.IsResourceError);
			}

			JsonValidator.ValidateUtf16((ushort*)null, 4, JsonValidationOptions.None, ref context, out var nullData);
			JsonValidator.ValidateUtf16((ushort*)null, 0, JsonValidationOptions.AllowEmpty, ref context,
				out var nullEmpty);

			Assert.AreEqual(JsonOperationError.InvalidArguments, nullData.ErrorCode);
			Assert.AreEqual(JsonOperationError.None, nullEmpty.ErrorCode, "Null data with zero length is an empty input.");
		}

		private static byte[] Utf8(string json) => Encoding.UTF8.GetBytes(json);
	}
}
