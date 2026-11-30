using System.Collections.Generic;
using System.IO;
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
	/// Runs <see cref="ValidateJsonSchemaUtf8Job"/> and <see cref="ValidateJsonSchemaUtf16Job"/> on the same input
	/// and expects the same verdict and the same error code from both, and the same result from the direct
	/// <see cref="JsonValidator"/> calls.
	/// </summary>
	public class SchemaValidationTwinTests
	{
		/// <remarks>Also an input set of the two-stage differential tests.</remarks>
		internal static IEnumerable<TestCaseData> Cases()
		{
			// Whole numbers
			yield return Case("#number", "42", true);
			yield return Case("#number", "-7", true);
			yield return Case("#number", "0", true);
			yield return Case("#number", "01", false);
			yield return Case("#number", "-", false);
			yield return Case("#number", "-x", false);
			yield return Case("#number", "1.5", false);
			yield return Case("#number", "\"1\"", false);
			yield return Case("#number", "9223372036854775807", true);
			yield return Case("#number", "9223372036854775808", false);
			yield return Case("#number", "-9223372036854775808", true);
			yield return Case("#number", "-9223372036854775809", false);
			yield return Case("#number(min: 0, max: 100)", "100", true);
			yield return Case("#number(min: 0, max: 100)", "101", false);
			yield return Case("#number(min: 0, max: 100)", "-1", false);
			yield return Case("[ #number(min: -5, max: 5) ]", "[ -5, 0, 5, 3, -1, 4, 2, -2, 1, -3, -4, 5 ]", true);
			yield return Case("[ #number(min: -5, max: 5) ]", "[ -5, 0, 5, 3, -1, 4, 2, -2, 1, -3, -4, 6 ]", false);

			// Decimal numbers
			yield return Case("#decimal", "-1.25e+3", true);
			yield return Case("#decimal(min: -1.5, max: 2.5)", "2.5", true);
			yield return Case("#decimal(min: -1.5, max: 2.5)", "2.6", false);
			yield return Case("#decimal(min: -1.5, max: 2.5)", "-15e-1", true);
			yield return Case("#decimal(min: -1.5, max: 2.5)", "-1.6", false);
			// Scaling by exact powers of ten up to 1e22, math.pow beyond; zero stays zero (0e999 was 0 * infinity, a
			// NaN that passed every bound)
			yield return Case("#decimal(min: 1)", "0e999", false);
			yield return Case("#decimal(min: -1, max: 1)", "0e999", true);
			yield return Case("#decimal(min: -1, max: 1)", "-0.0e-999", true);
			yield return Case("#decimal(min: 1e-22, max: 1e-21)", "5e-22", true);
			yield return Case("#decimal(min: 1e-22, max: 1e-21)", "2e-21", false);
			yield return Case("#decimal(min: 1e21, max: 1e22)", "0.5e22", true);
			yield return Case("#decimal(min: 1e21, max: 1e22)", "2e22", false);
			yield return Case("#decimal(max: 1e300)", "2e300", false);
			yield return Case("#decimal(min: 1e-300)", "5e-301", false);
			yield return Case("#decimal(min: 0.25, max: 0.75)", "0.333333333333333", true);
			yield return Case("#decimal", "1.", false);
			yield return Case("#decimal", "1e", false);

			// Strings (short, long, escapes, non-ASCII, unterminated)
			yield return Case("#string", "\"abc\"", true);
			yield return Case("#string", "\"\"", false);
			yield return Case("#string(empty: true)", "\"\"", true);
			yield return Case("#string", "\"0123456789abcdefghijklmnopqrstuvwxyz\"", true);
			yield return Case("#string", "\"0123456789abcdef\\\"quoted\\\" back\\\\slash \\u0041\\n tail tail tail\"", true);
			yield return Case("#string", "\"\\u004\"", false);
			yield return Case("#string", "\"bad \\x escape\"", false);
			yield return Case("#string", "\"Привіт, світ — ünïcødé, 日本語 ✓\"", true);
			yield return Case("#string", "\"0123456789abcdefghijklmnopqrstuvwxyz", false);
			yield return Case("#bool", "\"true\"", false);

			// Literals
			yield return Case("#bool", "true", true);
			yield return Case("#bool", "false", true);
			yield return Case("#bool", "tru", false);
			yield return Case("#bool", "fals", false);
			yield return Case("#bool", "null", false);
			yield return Case("#null", "null", true);
			yield return Case("#null", "nul", false);
			yield return Case("#null", "0", false);

			// Objects
			const string objectSchema = "{ \"a\": #number, #optional \"b\": #string }";
			yield return Case(objectSchema, "{\"a\": 1}", true);
			yield return Case(objectSchema, "{ \"b\": \"x\", \"a\": 1 }", true);
			yield return Case(objectSchema, "{\"b\": \"x\"}", false);
			yield return Case(objectSchema, "{}", false);
			yield return Case(objectSchema, "{\"a\": 1, \"c\": 2}", false);
			yield return Case(objectSchema, "{\"a\": 1,}", false);
			yield return Case(objectSchema, "{\"a\" 1}", false);
			yield return Case("#flexible { \"a\": #number }", "{\"a\": 1, \"c\": {\"deep\": [1, \"x\", null, true]}}", true);
			yield return Case("#flexible { \"a\": #number }", "{\"c\": 2}", false);

			// Duplicate keys: an error for schema properties; unknown keys under #flexible are not tracked
			yield return Case(objectSchema, "{\"a\": 1, \"a\": 2}", false);
			yield return Case(objectSchema, "{\"a\": 1, \"b\": \"x\", \"b\": \"y\"}", false);
			yield return Case("#flexible { \"a\": #number }", "{\"a\": 1, \"a\": 2}", false);
			yield return Case("#flexible { \"a\": #number }", "{\"a\": 1, \"c\": 1, \"c\": 2}", true);

			// Arrays
			yield return Case("[ #number ]", "[]", true);
			yield return Case("[ #number ]", "[1, 2, 3]", true);
			yield return Case("[ #number ]", "[1, \"x\"]", false);
			yield return Case("[ #number ]", "[1, 2", false);
			yield return Case("[ [ #bool ] ]", "[[true], [false, true], []]", true);

			// Anchors and references inside one schema
			const string referenceSchema = "{ \"node\": #anchor(Node) { \"v\": #number }, \"list\": [ #ref(Node) ] }";
			yield return Case(referenceSchema, "{\"node\": {\"v\": 1}, \"list\": [{\"v\": 2}, {\"v\": 3}]}", true);
			yield return Case(referenceSchema, "{\"node\": {\"v\": 1}, \"list\": [{\"v\": \"2\"}]}", false);

			// Stream level
			yield return Case("#number", "  \r\n\t 1 \n", true);
			yield return Case("#number", "1 x", false);
			yield return Case("#number", "1 2", false);
		}

		private static TestCaseData Case(string schema, string json, bool expectedValid)
		{
			return new TestCaseData(schema, json, expectedValid).SetName($"{schema} <- {json} => {expectedValid}");
		}

		[Test]
		[TestCaseSource(nameof(Cases))]
		public void Utf8AndUtf16_AgreeWithExpectedResult(string schemaText, string json, bool expectedValid)
		{
			using var schema = TestUtils.CompileSchema(schemaText);

			var utf8 = ValidateUtf8(schema, Encoding.UTF8.GetBytes(json));
			var utf16 = ValidateUtf16(schema, json);

			Assert.AreEqual(expectedValid, utf8.ErrorCode == JsonOperationError.None, $"UTF-8: {utf8.ErrorCode}");
			Assert.AreEqual(expectedValid, utf16.ErrorCode == JsonOperationError.None, $"UTF-16: {utf16.ErrorCode}");
			Assert.AreEqual(utf16.ErrorCode, utf8.ErrorCode, "UTF-8 and UTF-16 report different errors.");

			// Direct calls must match the jobs exactly (jobs wrap them)
			var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Temp);
			var view = schema.AsView();

			JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(json), view, JsonValidationOptions.None,
				ref context, out var direct8);
			JsonValidator.ValidateSchemaUtf16(json, view, JsonValidationOptions.None, ref context, out var direct16);

			AssertSameResult(utf8, direct8, "UTF-8 direct call");
			AssertSameResult(utf16, direct16, "UTF-16 direct call");
		}

		private static void AssertSameResult(in JsonOperationResult expected, in JsonOperationResult actual, string label)
		{
			Assert.AreEqual(expected.ErrorCode, actual.ErrorCode, label);
			Assert.AreEqual(expected.CharacterIndex, actual.CharacterIndex, label);
			Assert.AreEqual(expected.ErrorMetadata, actual.ErrorMetadata, label);
		}

		[Test]
		public void MonkeySample_IsValid()
		{
			var schemaText = File.ReadAllText(TestUtils.GetPackageFilePath("Data/Monkey.uvjsonschema"));
			var json = File.ReadAllText(TestUtils.GetPackageFilePath("Data/Monkey.json"));

			using var schema = TestUtils.CompileSchema(schemaText);

			var utf8 = ValidateUtf8(schema, Encoding.UTF8.GetBytes(json));
			var utf16 = ValidateUtf16(schema, json);

			Assert.AreEqual(JsonOperationError.None, utf8.ErrorCode, "UTF-8");
			Assert.AreEqual(JsonOperationError.None, utf16.ErrorCode, "UTF-16");
		}

		private static unsafe JsonOperationResult ValidateUtf8(in NativeJsonSchema schema, byte[] utf8)
		{
			using var result = new NativeReference<JsonOperationResult>(Allocator.TempJob);
			using var context = JsonValidationContext.ForSchema(schema.AsView(), JsonValidationContext.DefaultMaxDepth,
				Allocator.TempJob);

			fixed (byte* dataPtr = utf8)
			{
				var job = new ValidateJsonSchemaUtf8Job
				{
					DataPtr = dataPtr,
					Length = utf8.Length,
					Result = result,
					Nodes = schema.Nodes,
					Properties = schema.Properties,
					CanBeEmpty = false,
					Context = context
				};

				job.RunByRef();
			}

			return result.Value;
		}

		private static unsafe JsonOperationResult ValidateUtf16(in NativeJsonSchema schema, string utf16)
		{
			using var result = new NativeReference<JsonOperationResult>(Allocator.TempJob);
			using var context = JsonValidationContext.ForSchema(schema.AsView(), JsonValidationContext.DefaultMaxDepth,
				Allocator.TempJob);

			fixed (char* dataPtr = utf16)
			{
				var job = new ValidateJsonSchemaUtf16Job
				{
					DataPtr = dataPtr,
					Length = utf16.Length,
					Result = result,
					Nodes = schema.Nodes,
					Properties = schema.Properties,
					CanBeEmpty = false,
					Context = context
				};

				job.RunByRef();
			}

			return result.Value;
		}
	}
}
