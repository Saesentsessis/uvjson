using System;
using System.Collections.Generic;
using System.Globalization;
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
	/// Duplicate keys that no schema declares: an error against a schema, and with
	/// <see cref="JsonValidationOptions.RejectDuplicateKeys"/> without one. Every document is validated as UTF-8 and UTF-16, on
	/// its own (single-pass if it's short) and with spaces after it (two-stage).
	/// </summary>
	public class DuplicateKeyTests
	{
		private const string Flexible = "#flexible {}";

		[TestCase("{\"a\":1,\"a\":2}", 7)]
		[TestCase("{\"a\":1,\"b\":2,\"a\":1}", 13)]
		[TestCase("[{\"a\":1},{\"a\":1,\"a\":1}]", 16)]
		[TestCase("{\"\":1,\"\":2}", 6)]
		// The same key, spelled differently
		[TestCase("{\"id\":1,\"\\u0069d\":2}", 8)]
		[TestCase("{\"\\u0416\":1,\"\u0416\":2}", 12)]
		[TestCase("{\"a\\/b\":1,\"a/b\":2}", 10)]
		[TestCase("{\"\\uD83D\\uDE00\":1,\"\U0001F600\":2}", 18)]
		[TestCase("{\"exactly8\":1,\"exactly\\u0038\":2}", 14)]
		[TestCase("{\"sixteen letters!\":1,\"\\u0073ixteen letters!\":2}", 22)]
		// Around a nested object with the same keys
		[TestCase("{\"a\":{\"a\":{\"a\":1},\"b\":1},\"b\":2,\"a\":3}", 31)]
		public void Duplicate(string json, int index)
		{
			AssertFlexible(json, JsonOperationError.DuplicateObjectKey, index);
			AssertAll(null, json, JsonOperationError.DuplicateObjectKey, index, JsonValidationOptions.RejectDuplicateKeys);
			AssertAll(null, json, JsonOperationError.None, 0);
		}

		[TestCase("{\"a\":1,\"b\":2}")]
		[TestCase("{\"a\":1,\"A\":2,\"a \":3,\" a\":4,\"\":5,\"\\u0000\":6,\"a\\u0000\":7}")]
		[TestCase("{\"a\":{\"a\":{\"a\":1}}}")]
		[TestCase("[{\"a\":1},{\"a\":1}]")]
		[TestCase("{\"a\":\"b\",\"b\":\"a\"}")]
		// Prefixes of each other, across the 8 bytes hashed at a time
		[TestCase("{\"1234567\":1,\"12345678\":2,\"123456789\":3,\"1234567812345678\":4,\"12345678123456781\":5}")]
		public void Distinct(string json)
		{
			AssertFlexible(json, JsonOperationError.None, 0);
			AssertAll(null, json, JsonOperationError.None, 0, JsonValidationOptions.RejectDuplicateKeys);
		}

		// Declared keys were caught before. Undeclared ones are caught next to them, and in values without a schema
		[TestCase("#flexible { \"a\": #number }", "{\"x\":1,\"a\":2,\"x\":3}", 13)]
		[TestCase("#flexible { \"a\": #number }", "{\"a\":1,\"x\":{\"y\":1,\"y\":2}}", 18)]
		[TestCase("#flexible { \"a\": #number }", "{\"a\":1,\"x\":2,\"a\":3}", 13)]
		[TestCase("{ \"a\": #flexible {}, \"b\": #bool }", "{\"a\":{\"b\":1,\"b\":2},\"b\":true}", 12)]
		public void Schema_Duplicate(string schemaText, string json, int index)
		{
			AssertAll(schemaText, json, JsonOperationError.DuplicateObjectKey, index);
		}

		// What is wrong first is reported
		[TestCase("{\"a\":x,\"b\":1,\"b\":2}", JsonOperationError.InvalidValueToken, 5)]
		[TestCase("{\"a\":1,\"a\" 2}", JsonOperationError.DuplicateObjectKey, 7)]
		public void OtherErrors_KeepTheirOrder(string json, JsonOperationError code, int index)
		{
			AssertFlexible(json, code, index);
			AssertAll(null, json, code, index, JsonValidationOptions.RejectDuplicateKeys);
		}

		private static string Spell(string key, Random random)
		{
			var text = new StringBuilder("\"");

			foreach (var c in key)
			{
				if (c < 0x20 || c == '"' || c == '\\' || random.Next(12) == 0)
					text.Append("\\u").Append(((int)c).ToString(random.Next(2) == 0 ? "x4" : "X4"));
				else
					text.Append(c);
			}

			return text.Append('"').ToString();
		}

		private static string RandomKey(Random random)
		{
			var text = new StringBuilder();

			for (var length = random.Next(3) == 0 ? random.Next(20) : random.Next(1, 4); length > 0; length--)
				text.Append(random.Next(10) == 0 ? "\u0416" : random.Next(30) == 0 ? "\"" : ((char)('a' + random.Next(4))).ToString());

			return text.ToString();
		}

		// Writes a value, and notes the first key of an object that it already had
		private static void AppendValue(StringBuilder text, Random random, int depth, int width, ref int duplicate)
		{
			if (depth == 0 || random.Next(4) == 0)
			{
				text.Append(random.Next(2) == 0 ? "17" : "\"a\"");
				return;
			}

			if (random.Next(3) == 0)
			{
				text.Append('[');
				AppendValue(text, random, depth - 1, width, ref duplicate);
				text.Append(", ");
				AppendValue(text, random, depth - 1, width, ref duplicate);
				text.Append(']');
				return;
			}

			var keys = new HashSet<string>();
			text.Append('{');

			for (var count = random.Next(width); count > 0; count--)
			{
				var key = RandomKey(random);

				// Mostly distinct, so that the wide objects get to their end too
				if (keys.Contains(key) && random.Next(40) != 0)
					continue;

				if (keys.Count > 0)
					text.Append(random.Next(2) == 0 ? "," : " , ");

				if (keys.Add(key) == false && duplicate < 0)
					duplicate = text.Length;

				text.Append(Spell(key, random)).Append(random.Next(2) == 0 ? ":" : " : ");
				AppendValue(text, random, random.Next(depth), width / 2, ref duplicate);
			}

			text.Append('}');
		}

		[Test]
		public void RandomDocuments()
		{
			var random = new Random(25122026);
			var duplicates = 0;
			const int count = 6000;

			for (var n = 0; n < count; n++)
			{
				var text = new StringBuilder();
				var duplicate = -1;
				AppendValue(text, random, random.Next(1, 6), n % 20 == 0 ? 120 : 9, ref duplicate);

				var code = duplicate < 0 ? JsonOperationError.None : JsonOperationError.DuplicateObjectKey;
				duplicates += duplicate < 0 ? 0 : 1;

				AssertFlexible(text.ToString(), code, AtLeast0(duplicate));
				AssertAll(null, text.ToString(), code, AtLeast0(duplicate), JsonValidationOptions.RejectDuplicateKeys);
			}

			Assert.Greater(duplicates, count / 40);
			Assert.Less(duplicates, count / 2);

			static int AtLeast0(int index) => Math.Max(index, 0);
		}

		// Without duplicates, the option changes nothing: same code, position and token
		[Test]
		public void Option_GivesTheSameOtherErrors()
		{
			var inputs = DifferentialInputs.PrefixesAndMutations(DifferentialInputs.ReadSample("Data/Monkey.json").Substring(0, 900))
				.Concat(DifferentialInputs.BlockBoundaries().Select(pair => pair.json))
				.Concat(DifferentialInputs.NonAsciiAndEscapes);
			var compared = 0;

			foreach (var json in inputs)
			{
				var utf8 = Encoding.UTF8.GetBytes(json);
				var with = Validate(null, utf8, null, JsonValidationOptions.RejectDuplicateKeys);

				if (with.ErrorCode == JsonOperationError.DuplicateObjectKey)
					continue;

				var without = Validate(null, utf8, null, JsonValidationOptions.None);

				// Structural validation has one code for every wrong literal
				Assert.AreEqual(without.CharacterIndex, with.CharacterIndex, json);
				Assert.AreEqual(without.ErrorCode == JsonOperationError.None, with.ErrorCode == JsonOperationError.None, json);
				Assert.AreEqual(without.TokenLength, with.TokenLength, json);
				compared++;
			}

			Assert.Greater(compared, 1000);
		}

		#region Capacity

		private static string Wide(int keys, int last = -1)
		{
			return "{" + string.Join(",", Enumerable.Range(0, keys).Append(last).Select(i => $"\"key{i}\":0")) + "}";
		}

		[TestCase(15)]
		[TestCase(16)]
		[TestCase(17)]
		[TestCase(18)]
		[TestCase(1000)]
		[TestCase(4094)]
		public void WideObjects(int keys)
		{
			AssertFlexible(Wide(keys), JsonOperationError.None, 0);

			foreach (var duplicate in new[] { 0, keys / 2, keys - 1 })
			{
				var json = Wide(keys, duplicate);
				AssertFlexible(json, JsonOperationError.DuplicateObjectKey, json.LastIndexOf(",", StringComparison.Ordinal) + 1);
			}
		}

		[TestCase(0, 0)]
		[TestCase(1, 0)]
		[TestCase(2, 1)]
		[TestCase(10, 9)]
		[TestCase(17, 16)]
		[TestCase(18, 17)]
		[TestCase(100, 99)]
		public void MoreKeysThanTheCapacity_AreAResourceError(int capacity, int fitting)
		{
			using var schema = TestUtils.CompileSchema(Flexible);
			using var context = new JsonValidationContext(8, 0, capacity, Allocator.Persistent);
			var own = context;

			foreach (var padding in new[] { 0, 200 })
			{
				if (fitting > 0)
				{
					JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(Wide(fitting - 1) + new string(' ', padding)), schema.AsView(),
						JsonValidationOptions.None, ref own, out var fits);
					Assert.AreEqual(JsonOperationError.None, fits.ErrorCode);
				}

				var json = Wide(fitting) + new string(' ', padding);
				JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(json), schema.AsView(), JsonValidationOptions.None, ref own, out var result);

				Assert.AreEqual(JsonOperationError.SeenCapacityExceeded, result.ErrorCode);
				Assert.IsTrue(result.IsResourceError);
				StringAssert.Contains($"it has room for {capacity}.", result.ToString(json));
			}
		}

		[Test]
		public void Context_OnlyTakesMemoryForSchemasThatNeedIt()
		{
			foreach (var (text, capacity) in new[]
			         {
				         ("{ \"a\": [ #number ] }", 0), ("{ \"a\": #flexible {} }", 4096), ("#unique [ #number ]", 4096)
			         })
			{
				using var schema = TestUtils.CompileSchema(text);
				using var context = JsonValidationContext.ForSchema(schema.AsView(), 8, Allocator.Persistent);
				Assert.AreEqual(capacity, context.SeenCapacity, text);

				using var custom = JsonValidationContext.ForSchema(schema.AsView(), 8, Allocator.Persistent, 100);
				Assert.AreEqual(AtMost100(capacity), custom.SeenCapacity, text);
			}

			static int AtMost100(int capacity) => Math.Min(capacity, 100);
		}

		// A failure leaves the open objects in the set; the next document must not see them
		[Test]
		public void Context_IsReusableAfterAFailure()
		{
			using var schema = TestUtils.CompileSchema(Flexible);
			var context = new JsonValidationContext(64, Allocator.Persistent);
			var inner = Wide(300);
			var broken = "{\"key1\":" + inner.Substring(0, inner.Length - 1) + ",\"x\":[" + inner.Substring(0, inner.Length - 1) + ",]";

			for (var n = 0; n < 5; n++)
			{
				JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(broken), schema.AsView(), JsonValidationOptions.None, ref context, out var result);
				Assert.AreEqual(JsonOperationError.ExpectedObjectKey, result.ErrorCode);

				JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(Wide(300)), schema.AsView(), JsonValidationOptions.None, ref context, out result);
				Assert.AreEqual(JsonOperationError.None, result.ErrorCode);
			}

			context.Dispose();
		}

		// The set alone, against dictionaries: scopes that grow past the direct comparison, close and go on
		[Test]
		public unsafe void SeenSet_MatchesDictionaries([Values(1, 2, 3)] int seed)
		{
			var random = new Random(seed);
			using var context = new JsonValidationContext(1, 0, 3000, Allocator.Persistent);
			var set = context.SeenSet;
			set->Clear();

			var scopes = new Stack<Dictionary<ulong, int>>();

			for (var n = 0; n < 60000; n++)
			{
				var action = random.Next(100);

				if (scopes.Count == 0 || (action < 3 && scopes.Count < 12))
				{
					Assert.IsTrue(set->TryOpenScope());
					scopes.Push(new Dictionary<ulong, int>());
				}
				else if (action < 5 || scopes.Sum(scope => scope.Count + 1) > 2900)
				{
					set->CloseScope();
					scopes.Pop();
				}
				else
				{
					// Few values, and some that differ in their high bits only
					var value = (ulong)random.Next(400) << (random.Next(2) * 40);
					var cursor = -1;
					var entry = set->Find(value, ref cursor);

					Assert.AreEqual(scopes.Peek().TryGetValue(value, out var position), entry >= 0);

					if (entry >= 0)
					{
						Assert.AreEqual(position, set->PositionOf(entry));
						Assert.AreEqual(-1, set->Find(value, ref cursor));
						continue;
					}

					Assert.IsTrue(set->TryAdd(value, n));
					scopes.Peek().Add(value, n);
				}
			}
		}

		#endregion

		// Anything can be in the object
		private static void AssertFlexible(string json, JsonOperationError code, int index)
		{
			const string start = "{\"root\":";

			if (json[0] == '{')
				AssertAll(Flexible, json, code, index);
			else
				AssertAll(Flexible, start + json + "}", code, code == JsonOperationError.None ? 0 : index + start.Length);
		}

		private static void AssertAll(string schemaText, string json, JsonOperationError code, int index,
			JsonValidationOptions options = JsonValidationOptions.None)
		{
			foreach (var padding in new[] { 0, 200 })
			{
				var padded = json + new string(' ', padding);
				var utf8 = Validate(schemaText, Encoding.UTF8.GetBytes(padded), null, options);
				var utf16 = Validate(schemaText, null, padded, options);

				if (utf8.ErrorCode != code || utf16.ErrorCode != code || utf16.CharacterIndex != index ||
				    utf8.CharacterIndex != Encoding.UTF8.GetByteCount(json.Substring(0, index)))
					Assert.Fail($"Expected {code} at {index}, got {utf8} and {utf16}, padding {padding}: {json}");
			}
		}

		private static readonly Dictionary<string, NativeJsonSchema> Schemas = new();

		[OneTimeTearDown]
		public void DisposeSchemas()
		{
			foreach (var schema in Schemas.Values)
				schema.Dispose();

			Schemas.Clear();
		}

		private static JsonOperationResult Validate(string schemaText, byte[] utf8, string utf16, JsonValidationOptions options)
		{
			JsonSchemaView view = default;

			if (schemaText != null)
			{
				if (Schemas.TryGetValue(schemaText, out var schema) == false)
					Schemas[schemaText] = schema = TestUtils.CompileSchema(schemaText);

				view = schema.AsView();
			}

			var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);
			JsonOperationResult result;

			if (schemaText == null && utf16 == null)
				JsonValidator.ValidateUtf8(utf8, options, ref context, out result);
			else if (schemaText == null)
				JsonValidator.ValidateUtf16(utf16, options, ref context, out result);
			else if (utf16 == null)
				JsonValidator.ValidateSchemaUtf8(utf8, view, options, ref context, out result);
			else
				JsonValidator.ValidateSchemaUtf16(utf16, view, options, ref context, out result);

			context.Dispose();
			return result;
		}
	}
}
