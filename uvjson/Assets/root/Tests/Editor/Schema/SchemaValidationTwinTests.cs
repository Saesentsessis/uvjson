using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Jobs;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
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

			// Unsigned numbers
			yield return Case("#number(min: 0, max: 18446744073709551615)", "18446744073709551615", true);
			yield return Case("#number(min: 0, max: 18446744073709551615)", "18446744073709551616", false);
			yield return Case("#number(min: 0, max: 18446744073709551615)", "99999999999999999999", false);
			yield return Case("#number(min: 0, max: 18446744073709551615)", "184467440737095516150", false);
			yield return Case("#number(min: 0, max: 18446744073709551615)", "0", true);
			yield return Case("#number(min: 0, max: 18446744073709551615)", "-0", true);
			yield return Case("#number(min: 0, max: 18446744073709551615)", "00", false);
			yield return Case("#number(min: 0, max: 18446744073709551615)", "-1", false);
			yield return Case("#number(min: 0, max: 18446744073709551615)", "-", false);
			yield return Case("#number(min: 0, max: 18446744073709551615)", "-x", false);
			yield return Case("#number(min: 0, max: 18446744073709551615)", "1.5", false);
			yield return Case("#number(min: 0, max: 18446744073709551615)", "1e3", false);
			yield return Case("#number(min: 0, max: 18446744073709551615)", "null", false);
			yield return Case("#nullable #number(min: 0, max: 18446744073709551615)", "null", true);
			yield return Case("#number(min: 9223372036854775808, max: 9223372036854775809)", "9223372036854775808", true);
			yield return Case("#number(min: 9223372036854775808, max: 9223372036854775809)", "9223372036854775807", false);
			yield return Case("#number(min: 9223372036854775808, max: 9223372036854775809)", "9223372036854775810", false);
			yield return Case("#number(min: 5, max: 9223372036854775808)", "-0", false);
			yield return Case("[ #number(min: 7, max: 18446744073709551615) ]", "[ 7, 1234567890123456789, 12345678901234567890, 18446744073709551615 ]", true);
			yield return Case("[ #number(min: 7, max: 18446744073709551615) ]", "[ 7, 1234567890123456789, 12345678901234567890, 6 ]", false);
			yield return Case("{ \"a\": #number(min: 0, max: 18446744073709551615), \"b\": #bool }", "{ \"a\": 18446744073709551615 , \"b\": true }", true);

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
			// Too large for a double, with and without limits; small and padded exponents are not
			yield return Case("#decimal", "1e999", false);
			yield return Case("#decimal", "-1e999", false);
			yield return Case("#decimal", "1e1000", false);
			yield return Case("#decimal", "1e309", false);
			yield return Case("#decimal", "1.7976931348623157e308", true);
			yield return Case("#decimal", "-1.7976931348623157E+308", true);
			yield return Case("#decimal", "1.7976931348623159e308", false);
			yield return Case("#decimal", "1e-1000", true);
			yield return Case("#decimal", "1e0001", true);
			yield return Case("#decimal", "0e1000", true);
			yield return Case("#decimal", "100000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000", false);
			yield return Case("#decimal", "100000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000e-20", true);
			yield return Case("#decimal(max: 5)", "-1e1000", false);
			yield return Case("#decimal(max: 5)", "-1e999", false);
			yield return Case("#decimal(min: 1, max: 20)", "1e0001", true);
			yield return Case("#decimal(min: 1)", "1e-1000", false);
			yield return Case("#decimal(max: 100)", "100.0000000000005", true);
			yield return Case("#decimal(max: 100)", "100.00000000001", false);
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

			// String limits count like string.Length in both encodings, escapes decoded
			yield return Case("#string(min: 3, max: 5)", "\"ab\"", false);
			yield return Case("#string(min: 3, max: 5)", "\"abc\"", true);
			yield return Case("#string(min: 3, max: 5)", "\"abcde\"", true);
			yield return Case("#string(min: 3, max: 5)", "\"abcdef\"", false);
			yield return Case("#string(min: 3, max: 5)", "\"\\n\\t\"", false);
			yield return Case("#string(min: 3, max: 5)", "\"\\n\\t\\\\\"", true);
			yield return Case("#string(max: 5)", "\"\\u0041\\u0042\\u0043\\u0044\\u0045\"", true);
			yield return Case("#string(max: 5)", "\"\\u0041\\u0042\\u0043\\u0044\\u0045f\"", false);
			yield return Case("#string(min: 3, max: 5)", "\"Жіл日本\"", true);
			yield return Case("#string(min: 3, max: 5)", "\"Жі\"", false);
			yield return Case("#string(min: 3, max: 5)", "\"😀😀\"", true);
			yield return Case("#string(min: 3, max: 5)", "\"😀😀😀\"", false);
			yield return Case("#string(empty: true, max: 2)", "\"\"", true);
			yield return Case("#string(empty: true, max: 2)", "\"abc\"", false);
			yield return Case("[ #string(max: 40) ]", "[ \"0123456789abcdefghijklmnopqrstuvwxyz\"  \n , \"\" ]", false);
			yield return Case("[ #string(min: 36, max: 36) ]",
				"[ \"0123456789abcdefghijklmnopqrstuvwxyz\"  \n , \"0123456789abcdefghijklmnopqrstuvwxyz\"]", true);

			// Literals
			yield return Case("#bool", "true", true);
			yield return Case("#bool", "false", true);
			yield return Case("#bool", "tru", false);
			yield return Case("#bool", "fals", false);
			yield return Case("#bool", "null", false);

			// #nullable, before every type
			yield return Case("#nullable #bool", "null", true);
			yield return Case("#nullable #bool", "nul", false);
			yield return Case("#nullable #bool", "nullx", false);
			yield return Case("#nullable #bool", "true", true);
			yield return Case("#nullable #bool", "0", false);
			yield return Case("#nullable #string(min: 2)", "null", true);
			yield return Case("#nullable #string(min: 2)", "\"n\"", false);
			yield return Case("#nullable #number(max: 5)", " null ", true);
			yield return Case("#nullable #number(max: 5)", "6", false);
			yield return Case("#nullable #decimal", "null", true);
			yield return Case("#nullable { \"a\": #number }", "null", true);
			yield return Case("#nullable { \"a\": #number }", "{\"a\":null}", false);
			yield return Case("{ \"a\": #nullable #number }", "{\"a\":null}", true);
			yield return Case("{ \"a\": #nullable #number }", "{}", false);
			yield return Case("{ #optional \"a\": #nullable #number, \"b\": #number }", "{\"b\":1}", true);
			yield return Case("[ #nullable #number ]", "[1, null, 2, null]", true);
			yield return Case("[ #nullable #number ]", "null", false);
			yield return Case("#nullable [ #number ]", "null", true);
			yield return Case("#nullable [ #number ]", "[null]", false);
			yield return Case("#nullable #unique [ #number ]", "[1, 1]", false);
			yield return Case("#unique [ #nullable #number ]", "[1, null, 2, null]", false);
			yield return Case("#unique(id) [ #nullable { \"id\": #nullable #string } ]", "[null, {\"id\":null}, null, {\"id\":\"a\"}]", true);
			yield return Case("#unique(id) [ #nullable { \"id\": #nullable #string } ]", "[null, {\"id\":null}, null, {\"id\":null}]", false);

			// #any: whatever is valid JSON without duplicate keys
			foreach (var any in new[] { "null", "true", "-1.5e+3", "\"\"", "\"text\"", "{}", "[]", "{\"a\":{\"b\":[1,null]},\"c\":\"x\"}" })
			{
				yield return Case("#any", any, true);
				yield return Case("[ #any ]", $"[{any}, {any}]", true);
				yield return Case("{ \"a\": #any, \"b\": #number }", $"{{\"a\": {any}, \"b\": 1}}", true);
				yield return Case("{ \"a\": #any, \"b\": #number }", $"{{\"a\": {any}, \"b\": true}}", false);
			}

			yield return Case("[ #any ]", "[1, \"two\", null, {\"three\": 3}, [4, false], 5.5]", true);
			yield return Case("[ #any ]", "{}", false);
			yield return Case("[ #any ]", "[1, x]", false);
			yield return Case("[ #any ]", "[1, {\"a\": 1, \"a\": 2}]", false);
			yield return Case("[ #any ]", "[{\"a\": [1, 2}]", false);
			yield return Case("[ #any ]", "[01]", false);
			yield return Case("[ #any ]", "[\"\\x\"]", false);
			yield return Case("{ \"a\": #any }", "{}", false);
			yield return Case("#any", "", false);
			yield return Case("#any", "nul", false);
			yield return Case("#any", "1 2", false);

			// #unique arrays, and keys that nothing declares
			yield return Case("#unique [ #number ]", "[1, 2, 30, 4000000]", true);
			yield return Case("#unique [ #number ]", "[1, 2, 30, 2]", false);
			yield return Case("#unique [ #decimal ]", "[1.5, 2, 3e1, 30]", false);
			yield return Case("#unique [ #string ]", "[\"a\", \"\\u0062\", \"b\"]", false);
			yield return Case("#unique [ #string ]", "[\"twelve chars\", \"twelve chars!\", \"twelve char\"]", true);
			yield return Case("#unique [ #bool ]", "[true, false, true]", false);
			yield return Case("#unique(id) [ { \"id\": #string, \"n\": #number } ]", "[{\"id\":\"x\",\"n\":1},{\"n\":1,\"id\":\"y\"}]", true);
			yield return Case("#unique(id) [ { \"id\": #string, \"n\": #number } ]", "[{\"id\":\"x\",\"n\":1},{\"n\":1,\"id\":\"x\"}]", false);
			yield return Case("#unique(n) [ { \"n\": #decimal } ]", "[{\"n\":1},{\"n\":1.0}]", false);
			yield return Case("#flexible {}", "{\"a\":1,\"long enough key\":2,\"a\":3}", false);
			yield return Case("#flexible {}", "{\"long enough key\":1,\"long \\u0065nough key\":2}", false);
			yield return Case("#flexible { \"a\": #number }", "{\"a\":1,\"\u0416\":[{\"b\":1},{\"b\":1}],\"b\":2}", true);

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
			yield return Case("#flexible { \"a\": #number }", "{\"a\": 1, \"c\": 1, \"c\": 2}", false);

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
			var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);
			var view = schema.AsView();

			JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(json), view, JsonValidationOptions.None,
				ref context, out var direct8);
			JsonValidator.ValidateSchemaUtf16(json, view, JsonValidationOptions.None, ref context, out var direct16);
			context.Dispose();

			AssertSameResult(utf8, direct8, "UTF-8 direct call");
			AssertSameResult(utf16, direct16, "UTF-16 direct call");
		}

		private static void AssertSameResult(in JsonOperationResult expected, in JsonOperationResult actual, string label)
		{
			Assert.AreEqual(expected.ErrorCode, actual.ErrorCode, label);
			Assert.AreEqual(expected.CharacterIndex, actual.CharacterIndex, label);
			Assert.AreEqual(expected.ErrorMetadata, actual.ErrorMetadata, label);
			Assert.AreEqual(expected.TokenLength, actual.TokenLength, label);
		}

		[Test]
		public void MonkeySample_IsValid()
		{
			var schemaText = File.ReadAllText(TestUtils.GetSamplePath("Data/Monkey.uvjsonschema"));
			var json = File.ReadAllText(TestUtils.GetSamplePath("Data/Monkey.json"));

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
					Schema = schema.AsView(),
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
					Schema = schema.AsView(),
					Context = context
				};

				job.RunByRef();
			}

			return result.Value;
		}
	}
}
