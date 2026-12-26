using System.Linq;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using Random = System.Random;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// Which required key an object doesn't have, by <see cref="JsonOperationResult.GetMissingKey"/>,
	/// <see cref="JsonOperationResult.MissingKeyCount"/> and in messages. Every document is validated as UTF-8 and UTF-16, on
	/// its own (single-pass if it's short) and with spaces after it (two-stage).
	/// </summary>
	public class MissingKeyTests
	{
		private const string Prefix = "Error while validating schema: Missing ";

		// The position is the bracket that closes the object
		[TestCase("{ \"a\": #bool, \"b\": #bool }", "{\"a\":true}", 9, "b", 1)]
		[TestCase("{ \"a\": #bool, \"b\": #bool }", "{\"b\":true }", 10, "a", 1)]
		[TestCase("{ \"a\": #bool, \"b\": #bool, \"c\": #bool }", "{\"b\":true}", 9, "a", 2)]
		[TestCase("{ \"a\": #bool, \"b\": #bool }", "{}", 1, "a", 2)]
		[TestCase("{ \"a\": #bool }", "{ \n }", 4, "a", 1)]
		// Optional keys don't count, wherever they are declared
		[TestCase("{ #optional \"o\": #bool, \"a\": #bool, #optional \"p\": #bool, \"b\": #bool }", "{\"o\":true,\"a\":true}", 18, "b", 1)]
		// The inner object, not the first or the outer one
		[TestCase("{ \"x\": #bool, \"in\": { \"y\": #bool, \"z\": #bool } }", "{\"in\":{\"y\":true}}", 15, "z", 1)]
		[TestCase("[ { \"id\": #number, \"n\": #bool } ]", "[{\"id\":1,\"n\":true},{\"id\":2}]", 26, "n", 1)]
		[TestCase("[ { \"id\": #number } ]", "[{\"id\":1},{}]", 11, "id", 1)]
		[TestCase("#flexible { \"a\": #bool }", "{\"b\":{}}", 7, "a", 1)]
		[TestCase("{ \"a\": { #optional \"o\": #bool }, \"b\": #bool }", "{\"a\":{}}", 7, "b", 1)]
		// Any key can be required
		[TestCase("{ \"\\u0416 \\n\": #bool }", "{ }", 2, "\u0416 \n", 1)]
		[TestCase("{ \"\": #bool }", "{ }", 2, "", 1)]
		public void MissingKey(string schemaText, string json, int index, string key, int count)
		{
			using var schema = TestUtils.CompileSchema(schemaText);

			foreach (var padding in new[] { 0, 200 })
			foreach (var isUtf16 in new[] { false, true })
			{
				var result = Validate(schema, json + new string(' ', padding), isUtf16);

				Assert.AreEqual(JsonOperationError.MissingRequiredFields, result.ErrorCode);
				Assert.AreEqual(index, result.CharacterIndex);
				Assert.AreEqual(index, result.TokenStart);
				Assert.AreEqual(0, result.TokenLength);
				Assert.AreEqual(key, Encoding.UTF8.GetString(result.GetMissingKey(schema.AsView())));
				Assert.AreEqual(count, result.MissingKeyCount);
			}
		}

		[TestCase("{\"a\":1}", "required key 'b' and 1 more. (1:7)", "2 required keys. (1:7)")]
		[TestCase("{\"b\":1,\n\"c \\n\":1}", "required key 'a'. (2:9)", "1 required key. (2:9)")]
		[TestCase("{\"a\":1,\"b\":1}", "required key 'c \\n'. (1:13)", "1 required key. (1:13)")]
		public void Message_NamesTheKey(string json, string withSchema, string withoutSchema)
		{
			using var schema = TestUtils.CompileSchema("{ \"a\": #number, \"b\": #number, \"c \\n\": #number }");
			var view = schema.AsView();
			var bytes = Encoding.UTF8.GetBytes(json);
			var utf8 = Validate(schema, json, false);
			var utf16 = Validate(schema, json, true);

			Assert.AreEqual(Prefix + withSchema, utf8.ToString(bytes, view));
			Assert.AreEqual(Prefix + withSchema, utf16.ToString(json, view));
			Assert.AreEqual(Prefix + withSchema, utf8.ToFixedString(bytes, view).ToString());
			Assert.AreEqual(Prefix + withSchema, utf16.ToFixedString(json, view, false).ToString());
			Assert.AreEqual(Prefix + withoutSchema, utf8.ToString(bytes));
			Assert.AreEqual(Prefix + withoutSchema, utf16.ToString(json));
			Assert.AreEqual(Prefix + withoutSchema, utf16.ToString(json, default(JsonSchemaView)));
		}

		// Other errors don't need the schema, and get the same message with it
		[Test]
		public void OtherErrors_AreTheSameWithTheSchema()
		{
			using var schema = TestUtils.CompileSchema("{ \"a\": #number(max: 5) }");
			const string json = "{\"a\": 6}";
			var result = Validate(schema, json, true);

			Assert.AreEqual(JsonOperationError.WholeNumberIsTooLarge, result.ErrorCode);
			Assert.AreEqual(result.ToString(json), result.ToString(json, schema.AsView()));
			Assert.AreEqual(0, result.GetMissingKey(schema.AsView()).Length);
			Assert.AreEqual(0, result.MissingKeyCount);
			Assert.AreEqual("Success", JsonOperationResult.Succeeded.ToString(json, schema.AsView()));
		}

		// A schema with fewer properties must not be read past its end
		[Test]
		public void AnotherSchema_GivesNoKey()
		{
			using var schema = TestUtils.CompileSchema("{ \"a\": #bool, \"b\": #bool, \"c\": #bool }");
			using var other = TestUtils.CompileSchema("{ \"x\": #bool }");
			const string json = "{\"a\":true,\"b\":true}";
			var result = Validate(schema, json, true);

			Assert.AreEqual(0, result.GetMissingKey(other.AsView()).Length);
			Assert.AreEqual(Prefix + "1 required key. (1:19)", result.ToString(json, other.AsView()));
		}

		// Across the 64 bits of a word, against counting them by hand
		[Test]
		public void WideObjects([Values(1, 63, 64, 65, 130)] int required)
		{
			var optional = 5;
			var schemaText = "{ " + string.Join(", ", Enumerable.Range(0, required).Select(i => $"\"r{i}\": #number")
				.Concat(Enumerable.Range(0, optional).Select(i => $"#optional \"o{i}\": #number"))) + " }";
			using var schema = TestUtils.CompileSchema(schemaText);
			var random = new Random(required);

			for (var n = 0; n < 40; n++)
			{
				var chance = random.NextDouble();
				var present = Enumerable.Range(0, required).Where(_ => random.NextDouble() < chance).ToList();
				var missing = Enumerable.Range(0, required).Except(present).ToList();
				var keys = present.Select(i => $"\"r{i}\":1").Append("\"o3\":1").OrderBy(_ => random.Next());
				var json = "{" + string.Join(",", keys) + "}";

				foreach (var isUtf16 in new[] { false, true })
				{
					var result = Validate(schema, json, isUtf16);

					Assert.AreEqual(missing.Count == 0 ? JsonOperationError.None : JsonOperationError.MissingRequiredFields, result.ErrorCode);
					Assert.AreEqual(missing.Count, result.MissingKeyCount);

					if (missing.Count > 0)
						Assert.AreEqual($"r{missing[0]}", Encoding.UTF8.GetString(result.GetMissingKey(schema.AsView())));
				}
			}
		}

		private static JsonOperationResult Validate(in NativeJsonSchema schema, string json, bool isUtf16)
		{
			var view = schema.AsView();
			var context = JsonValidationContext.ForSchema(view, JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);
			JsonOperationResult result;

			if (isUtf16)
				JsonValidator.ValidateSchemaUtf16(json, view, JsonValidationOptions.None, ref context, out result);
			else
				JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(json), view, JsonValidationOptions.None, ref context, out result);

			context.Dispose();
			return result;
		}
	}
}
