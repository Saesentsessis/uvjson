using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using Random = System.Random;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// <c>#unique</c> arrays: what the schema compiler accepts, and what validation finds equal. Every document is validated as
	/// UTF-8 and UTF-16, on its own (single-pass if it's short) and with spaces after it (two-stage).
	/// </summary>
	public class UniqueElementTests
	{
		private const JsonOperationError Duplicate = JsonOperationError.DuplicateArrayElement;

		#region Values

		[TestCase("#unique [ #number ]", "[1,2,3,-1,0]", -1)]
		[TestCase("#unique [ #number ]", "[1,2, 1 ]", 6)]
		[TestCase("#unique [ #number ]", "[0,-0]", 3)]
		[TestCase("#unique [ #number ]", "[-9223372036854775808,9223372036854775807,-9223372036854775808]", 42)]
		[TestCase("#unique [ #number ]", "[]", -1)]
		[TestCase("#unique [ #number ]", "[5]", -1)]
		// Few enough values for one word
		[TestCase("#unique [ #number(min: -3, max: 60) ]", "[60,-3,0,1,-2]", -1)]
		[TestCase("#unique [ #number(min: -3, max: 60) ]", "[60,-3,0,60]", 9)]
		[TestCase("#unique [ #number(min: -3, max: 60) ]", "[-3,60,-3]", 7)]
		[TestCase("#unique [ #number(min: -3, max: 61) ]", "[-3,61,-3]", 7)]
		[TestCase("#unique [ #number(min: -9223372036854775808, max: 9223372036854775807) ]", "[0,64,128,0]", 10)]
		[TestCase("#unique [ #bool ]", "[true,false]", -1)]
		[TestCase("#unique [ #bool ]", "[true,false,true]", 12)]
		// Null is a value like any other
		[TestCase("#unique [ #nullable #bool ]", "[true,null,false]", -1)]
		[TestCase("#unique [ #nullable #bool ]", "[null, null]", 7)]
		[TestCase("#unique [ #number(min: 0, max: 18446744073709551615) ]", "[18446744073709551615,1,18446744073709551614,0]", -1)]
		[TestCase("#unique [ #number(min: 0, max: 18446744073709551615) ]", "[18446744073709551615,1,18446744073709551615]", 24)]
		[TestCase("#unique [ #number(min: 0, max: 18446744073709551615) ]", "[0,9223372036854775808,-0]", 23)]
		[TestCase("#unique [ #nullable #number(min: 0, max: 18446744073709551615) ]", "[18446744073709551615,null,0,null]", 29)]
		// Few possible values
		[TestCase("#unique [ #number(min: 18446744073709551552, max: 18446744073709551615) ]", "[18446744073709551615,18446744073709551552,18446744073709551553]", -1)]
		[TestCase("#unique [ #number(min: 18446744073709551552, max: 18446744073709551615) ]", "[18446744073709551552,18446744073709551615,18446744073709551552]", 43)]
		[TestCase("#unique [ #number(min: 9223372036854775800, max: 9223372036854775810) ]", "[9223372036854775807,9223372036854775808,9223372036854775807]", 41)]
		[TestCase("#unique [ #nullable #number ]", "[null,1,0,-1]", -1)]
		[TestCase("#unique [ #nullable #number ]", "[0,null,1,null]", 10)]
		[TestCase("#unique [ #nullable #number ]", "[0,null,1,0]", 10)]
		[TestCase("#unique [ #nullable #number(min: 0, max: 63) ]", "[63,null,0,62]", -1)]
		[TestCase("#unique [ #nullable #number(min: 0, max: 63) ]", "[63,null,0,null]", 11)]
		[TestCase("#unique [ #nullable #decimal ]", "[0.0,null,1.5,null]", 14)]
		[TestCase("#unique [ #nullable #string ]", "[\"null\",null,\"n\",\"ull\"]", -1)]
		[TestCase("#unique [ #nullable #string ]", "[null,\"null\",null]", 13)]
		[TestCase("#unique [ #nullable #string ]", "[\"a\", null, \"a\"]", 12)]
		// Equal numbers, however they are written
		[TestCase("#unique [ #decimal ]", "[1.0,1.5,2,1.50]", 11)]
		[TestCase("#unique [ #decimal ]", "[100,1e2]", 5)]
		[TestCase("#unique [ #decimal ]", "[0.0,-0]", 5)]
		[TestCase("#unique [ #decimal ]", "[1.1,-1.1,11,0.11]", -1)]
		[TestCase("#unique [ #decimal(min: 0, max: 9) ]", "[1.25,1.250]", 6)]
		// And equal texts
		[TestCase("#unique [ #string ]", "[\"a\",\"b\",\"A\",\"ab\"]", -1)]
		[TestCase("#unique [ #string ]", "[\"a\",\"b\",\"\\u0061\"]", 9)]
		[TestCase("#unique [ #string(empty: true) ]", "[\"\",\"x\",\"\"]", 8)]
		[TestCase("#unique [ #string ]", "[\"\u0416\",\"\\u0416\"]", 5)]
		public void Elements(string schemaText, string json, int duplicate)
		{
			AssertAll(schemaText, json, duplicate < 0 ? JsonOperationError.None : Duplicate, Math.Max(duplicate, 0));
		}

		// Only elements of the same array count
		[TestCase("[ #unique [ #number ] ]", "[[1,2],[1,2],[2,2]]", 16)]
		[TestCase("{ \"a\": #unique [ #string ], \"b\": [ #string ] }", "{\"b\":[\"x\",\"x\"],\"a\":[\"x\",\"x\"]}", 24)]
		[TestCase("#flexible { \"a\": #unique [ #number ] }", "{\"x\":1,\"a\":[1,2,3],\"y\":[1,1],\"x\":0}", -2)]
		public void Nesting(string schemaText, string json, int duplicate)
		{
			// -2: the duplicate key after the array is found, so the array's scope was closed properly
			if (duplicate == -2)
				AssertAll(schemaText, json, JsonOperationError.DuplicateObjectKey, json.LastIndexOf("\"x\"", StringComparison.Ordinal));
			else
				AssertAll(schemaText, json, Duplicate, duplicate);
		}

		[TestCase("#unique(id) [ { \"id\": #number, \"n\": #number } ]", "[{\"id\":1,\"n\":5},{\"id\":2,\"n\":5}]", -1)]
		[TestCase("#unique(id) [ { \"id\": #number, \"n\": #number } ]", "[{\"id\":1,\"n\":5},{\"n\":6,\"id\" : 1}]", 30)]
		[TestCase("#unique(id) [ { \"id\": #number(min: 0, max: 18446744073709551615) } ]", "[{\"id\":18446744073709551615},{\"id\":1},{\"id\":18446744073709551615}]", 44)]
		[TestCase("#unique(n) [ { \"id\": #number, \"n\": #decimal } ]", "[{\"id\":1,\"n\":5},{\"id\":2,\"n\":5.0}]", 28)]
		[TestCase("#unique(\"item id\") [ { \"item id\": #string } ]", "[{\"item id\":\"a\"},{\"item id\":\"\\u0061\"}]", 28)]
		[TestCase("#unique(id) [ { \"id\": #string } ]", "[{\"\\u0069d\":\"a\"},{\"id\":\"a\"}]", 23)]
		// Objects without the key are all fine
		[TestCase("#unique(id) [ { #optional \"id\": #number } ]", "[{},{\"id\":1},{},{\"id\":2}]", -1)]
		[TestCase("#unique(id) [ { #optional \"id\": #number, #optional \"n\": #bool } ]", "[{\"id\":1},{\"n\":true},{\"id\":1}]", 27)]
		// Null counts as a value of the key, but an element that is null has no key
		[TestCase("#unique(id) [ { \"id\": #nullable #number } ]", "[{\"id\":0},{\"id\":null},{\"id\":1}]", -1)]
		[TestCase("#unique(id) [ { \"id\": #nullable #number } ]", "[{\"id\":null},{\"id\":1},{\"id\":null}]", 28)]
		[TestCase("#unique(id) [ { \"id\": #nullable #string } ]", "[{\"id\":null},{\"id\":\"null\"},{\"id\":\"null\"}]", 33)]
		[TestCase("#unique(id) [ #nullable { #optional \"id\": #number } ]", "[null,{\"id\":1},null,{},null]", -1)]
		[TestCase("#unique(id) [ #nullable { #optional \"id\": #number } ]", "[null,{\"id\":1},null,{\"id\":1}]", 26)]
		// The elements' own undeclared keys, and the same key deeper down
		[TestCase("#unique(id) [ #flexible { \"id\": #number } ]", "[{\"x\":1,\"id\":1,\"y\":{\"id\":2}},{\"id\":2,\"x\":1}]", -1)]
		[TestCase("#unique(id) [ #flexible { \"id\": #number } ]", "[{\"x\":1,\"id\":1,\"y\":{\"id\":2}},{\"id\":1,\"x\":1}]", 35)]
		[TestCase("#unique(id) [ { \"id\": #number, \"in\": #unique(id) [ { \"id\": #number } ] } ]",
			"[{\"id\":1,\"in\":[{\"id\":1},{\"id\":2}]},{\"id\":2,\"in\":[{\"id\":1},{\"id\":1}]}]", 64)]
		public void ByKey(string schemaText, string json, int duplicate)
		{
			AssertAll(schemaText, json, duplicate < 0 ? JsonOperationError.None : Duplicate, Math.Max(duplicate, 0));
		}

		[TestCase("[1,1.5]", JsonOperationError.InvalidArrayContinuation, 4)]
		[TestCase("[1,1", JsonOperationError.DuplicateArrayElement, 3)]
		[TestCase("[1,", JsonOperationError.UnexpectedEndWhileParsingValue, 3)]
		[TestCase("[1,\"a\"]", JsonOperationError.ValueIsNotANumber, 3)]
		public void OtherErrors_KeepTheirOrder(string json, JsonOperationError code, int index)
		{
			// The number before the point is a duplicate too, and it comes first
			if (json == "[1,1.5]")
				(code, index) = (JsonOperationError.DuplicateArrayElement, 3);

			AssertAll("#unique [ #number ]", json, code, index);
		}

		[Test]
		public void Message_ShowsTheElement()
		{
			using var schema = TestUtils.CompileSchema("#unique [ #string ]");
			var context = JsonValidationContext.ForSchema(schema.AsView(), 8, Allocator.Persistent);
			const string json = "[\"sword\", \"sword\"]";
			JsonValidator.ValidateSchemaUtf16(json, schema.AsView(), JsonValidationOptions.None, ref context, out var result);
			context.Dispose();

			Assert.AreEqual("Error while validating schema: Duplicate array element. (1:11): \"sword\"", result.ToString(json));
		}

		// Random arrays of every type and length, against sets of the values themselves
		[Test]
		public void RandomArrays([Values(0, 1, 2, 3, 4)] int kind)
		{
			var random = new Random(kind + 77);
			var schemaText = new[]
			{
				"#unique [ #number ]", "#unique [ #number(min: 1, max: 64) ]", "#unique [ #decimal ]", "#unique [ #string(empty: true) ]",
				"#unique(id) [ #flexible { \"n\": #number, #optional \"id\": #string(empty: true) } ]"
			}[kind];
			var duplicates = 0;
			const int count = 1500;

			for (var n = 0; n < count; n++)
			{
				var seen = new HashSet<string>();
				var text = new StringBuilder("[");
				var duplicate = -1;
				var range = new[] { 5, 60, 4000, 1 << 30 }[random.Next(4)];

				for (var i = random.Next(random.Next(3) == 0 ? 200 : 12); i > 0; i--)
				{
					if (text.Length > 1)
						text.Append(random.Next(2) == 0 ? "," : " , ");

					var number = kind == 1 ? random.Next(1, 65) : random.Next(range) - range / 3;
					var value = kind == 2 ? (number / 8.0).ToString("R", CultureInfo.InvariantCulture) : number.ToString();

					// Mostly distinct, so that long arrays get to their end too
					if (seen.Contains(value) && random.Next(5) != 0)
						continue;

					var written = value;

					if (kind == 2 && random.Next(3) == 0)
						written = (value.Contains(".") ? value : value + ".0") + "00";

					if (kind == 3 || kind == 4)
						written = "\"" + (random.Next(4) == 0 && value.Length > 1 ? value.Substring(0, 1) + "\\u003" + value[1] + value.Substring(2) : value) + "\"";

					var hasValue = kind != 4 || random.Next(8) != 0;

					if (kind == 4)
						text.Append("{\"x").Append(random.Next(9)).Append("\":{\"id\":0},\"n\":1");

					if (kind == 4 && hasValue)
						text.Append(", \"id\" : ");

					if (hasValue && seen.Add(value) == false && duplicate < 0)
						duplicate = text.Length;

					if (hasValue)
						text.Append(written);

					if (kind == 4)
						text.Append('}');
				}

				text.Append(']');

				// A comma can be left over where a value was skipped
				var json = text.ToString();

				if (json.Replace(" ", "").Contains(",,") || json.Replace(" ", "").EndsWith(",]"))
				{
					n--;
					continue;
				}

				duplicates += duplicate < 0 ? 0 : 1;
				AssertAll(schemaText, json, duplicate < 0 ? JsonOperationError.None : Duplicate, Math.Max(duplicate, 0));
			}

			Assert.Greater(duplicates, count / 60);
			Assert.Less(duplicates, count * 9 / 10);
		}

		[Test]
		public void LongArray_UsesTheCapacity()
		{
			var json = "[" + string.Join(",", Enumerable.Range(0, 4095)) + "]";
			AssertAll("#unique [ #number ]", json, JsonOperationError.None, 0);

			json = "[" + string.Join(",", Enumerable.Range(0, 4096)) + "]";
			AssertAll("#unique [ #number ]", json, JsonOperationError.SeenCapacityExceeded, json.LastIndexOf(',') + 1);
		}

		#endregion

		#region Schema

		[TestCase("#unique [ #number ]", -1)]
		[TestCase("#unique[#number]", -1)]
		[TestCase("[ #unique [ #string ] ]", -1)]
		[TestCase("#unique ( id ) [ { \"id\": #number } ]", 0)]
		[TestCase("#unique(\"id\") [ { \"id\": #number } ]", 0)]
		[TestCase("#unique(n) [ { \"a\": #bool, \"b\": #bool, \"n\": #decimal } ]", 2)]
		// Required properties come first
		[TestCase("#unique(o) [ { #optional \"o\": #string, \"b\": #bool } ]", 1)]
		[TestCase("#unique(level-1) [ { \"level-1\": #string } ]", 0)]
		[TestCase("#unique(\"a \\\"b\\u0021\") [ { \"a \\\"b!\": #string } ]", 0)]
		// Through references, also declared later
		[TestCase("#unique(id) [ #anchor(Item) { \"id\": #number } ]", 0)]
		[TestCase("{ \"a\": #unique(id) [ #ref(Item) ], \"b\": #anchor(Item) { \"x\": #bool, \"id\": #number } }", 1)]
		[TestCase("{ \"a\": #anchor(Id) #number, \"b\": #unique [ #ref(Id) ] }", -1)]
		public void Schema_Compiles(string schemaText, int property)
		{
			using var schema = TestUtils.CompileSchema(schemaText);
			var unique = schema.Nodes.ToArray().Where(node => node.Type == JsonSchemaType.Array && node.EnforceUniqueElements).ToList();

			Assert.IsNotEmpty(unique);
			Assert.IsTrue(unique.All(node => node.UniquePropertyIndex == property));
		}

		// The same array with and without #unique, or by other keys, are different nodes
		[Test]
		public void Schema_KeepsArraysApart()
		{
			using var schema = TestUtils.CompileSchema("{ \"a\": [ #number ], \"b\": #unique [ #number ], \"c\": #unique [ #number ], " +
			                                           "\"d\": #unique(x) [ { \"x\": #number, \"y\": #number } ], \"e\": #unique(y) [ { \"x\": #number, \"y\": #number } ] }");

			Assert.AreEqual(4, schema.Nodes.ToArray().Count(node => node.Type == JsonSchemaType.Array));
			AssertAll("{ \"a\": [ #number ], \"b\": #unique [ #number ] }", "{\"a\":[1,1],\"b\":[1,1]}", Duplicate, 18);
		}

		[TestCase("#unique", JsonOperationError.ValueIsNotAnArray, 7)]
		[TestCase("#unique #number", JsonOperationError.ValueIsNotAnArray, 8)]
		[TestCase("#unique { \"a\": #bool }", JsonOperationError.ValueIsNotAnArray, 8)]
		[TestCase("#unique #ref(List)", JsonOperationError.ValueIsNotAnArray, 8)]
		[TestCase("#unique(id) #bool", JsonOperationError.ValueIsNotAnArray, 12)]
		[TestCase("#unique() [ { \"a\": #number } ]", JsonOperationError.InvalidUniqueDeclaration, 0)]
		[TestCase("#unique(a", JsonOperationError.InvalidUniqueDeclaration, 0)]
		[TestCase("#unique(a b) [ { \"a\": #number } ]", JsonOperationError.InvalidUniqueDeclaration, 0)]
		[TestCase("#unique(\"a", JsonOperationError.UnexpectedEndWhileParsingKey, 10)]
		// Nothing to compare whole objects and arrays with, and only numbers and strings make a key
		[TestCase("[ #unique [ { \"a\": #number } ] ]", JsonOperationError.InvalidUniqueDeclaration, 2)]
		[TestCase("[ #unique [ [ #number ] ] ]", JsonOperationError.InvalidUniqueDeclaration, 2)]
		[TestCase("[ #unique(a) [ #number ] ]", JsonOperationError.InvalidUniqueDeclaration, 2)]
		[TestCase("[ #unique(b) [ { \"a\": #number } ] ]", JsonOperationError.InvalidUniqueDeclaration, 2)]
		[TestCase("[ #unique(a) [ { \"a\": #bool } ] ]", JsonOperationError.InvalidUniqueDeclaration, 2)]
		[TestCase("[ #unique [ #any ] ]", JsonOperationError.InvalidUniqueDeclaration, 2)]
		[TestCase("[ #unique [ #nullable { \"a\": #number } ] ]", JsonOperationError.InvalidUniqueDeclaration, 2)]
		[TestCase("[ #unique(a) [ { \"a\": #any } ] ]", JsonOperationError.InvalidUniqueDeclaration, 2)]
		[TestCase("[ #nullable #unique(a) [ { \"a\": #nullable #bool } ] ]", JsonOperationError.InvalidUniqueDeclaration, 12)]
		[TestCase("{ \"b\": #bool, \"a\": #unique(b) [ { \"a\": #number } ] }", JsonOperationError.InvalidUniqueDeclaration, 19)]
		public void Schema_IsAnError(string schemaText, JsonOperationError code, int index)
		{
			var context = new NativeJsonSchema.ImportContext(32, 256, Allocator.TempJob);

			try
			{
				using var text = new NativeArray<byte>(Encoding.UTF8.GetBytes(schemaText), Allocator.TempJob);
				NativeJsonSchema.Traverse(text, ref context);

				Assert.AreEqual(code, context.OperationResult.Value.ErrorCode);
				Assert.AreEqual(index, context.OperationResult.Value.CharacterIndex);
			}
			finally
			{
				context.Dispose();
			}
		}

		[TestCase("#unique [ #number ]")]
		[TestCase("#nullable #unique [ #nullable #number ]")]
		[TestCase("[ #unique(id) [ { \"a\": #bool, \"id\": #string } ] ]")]
		[TestCase("#unique(\"a \\\"b\") [ { \"a \\\"b\": #string } ]")]
		public void SchemaToString_CompilesToTheSameSchema(string schemaText)
		{
			using var schema = TestUtils.CompileSchema(schemaText);
			var printed = System.Text.RegularExpressions.Regex.Replace(JsonUtils.SchemaToString(in schema, null, null), "<[^>]*>", "");
			using var again = TestUtils.CompileSchema(printed);

			CollectionAssert.AreEqual(schema.Nodes.ToArray(), again.Nodes.ToArray(), printed);
		}

		#endregion

		private static void AssertAll(string schemaText, string json, JsonOperationError code, int index)
		{
			if (Schemas.TryGetValue(schemaText, out var schema) == false)
				Schemas[schemaText] = schema = TestUtils.CompileSchema(schemaText);

			var view = schema.AsView();
			var context = JsonValidationContext.ForSchema(view, JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);

			foreach (var padding in new[] { 0, 200 })
			{
				var padded = json + new string(' ', padding);
				JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(padded), view, JsonValidationOptions.None, ref context, out var utf8);
				JsonValidator.ValidateSchemaUtf16(padded, view, JsonValidationOptions.None, ref context, out var utf16);

				if (utf8.ErrorCode != code || utf16.ErrorCode != code || utf16.CharacterIndex != index + PaddedEnd(code, padding) ||
				    utf8.CharacterIndex != Encoding.UTF8.GetByteCount(json.Substring(0, index)) + PaddedEnd(code, padding))
					Assert.Fail($"Expected {code} at {index}, got {utf8} and {utf16}, padding {padding}: {json}");
			}

			context.Dispose();
		}

		// The end of the input moves with the padding
		private static int PaddedEnd(JsonOperationError code, int padding)
		{
			return code == JsonOperationError.UnexpectedEndWhileParsingValue ? padding : 0;
		}

		private static readonly Dictionary<string, NativeJsonSchema> Schemas = new();

		[OneTimeTearDown]
		public void DisposeSchemas()
		{
			foreach (var schema in Schemas.Values)
				schema.Dispose();

			Schemas.Clear();
		}
	}
}
