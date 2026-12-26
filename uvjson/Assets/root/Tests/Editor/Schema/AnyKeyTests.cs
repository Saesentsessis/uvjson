using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// Any JSON string can be a key, in a schema and in a document, and two keys are the same if they are after their escapes
	/// are decoded, however either is written.
	/// </summary>
	public class AnyKeyTests
	{
		// Enough copies for the two-stage validator
		private const int ManyCopies = 24;

		// As C# holds them. Chosen to be mistaken for each other: raw text against decoded, UTF-8 bytes against UTF-16 units
		private static readonly string[] Keys =
		{
			"id", "Id", "level-1", "1001", "my key", "a.b/c", "", " ", "~", "@7F",
			// A backslash and 'b', against a backspace, and the letters alone
			"a^b", "a@08", "ab", "a^^b",
			// Quotes and what stands before them
			"a@22b", "a", "a^", "@22",
			"@00", "a@00", "@0A", "@1F",
			// U+00E9, and the two units that equal its UTF-8 bytes
			"@E9", "@C3@A9", "e@301",
			"@43A@43B@44E@447", "@65E5@672C", "@D83D@DE00", "@FFFF",
			// Around the 15 units a table takes, plain or not
			"abcdefghijklmn@E9", "abcdefghijklmno", "abcdefghijklmnop", "abcdefghijklmno@E9", "a-key-that-is-longer-than-a-table-takes",
			"#optional", "#ref(id)", "{}[],:"
		};

		private static IEnumerable<string> DecodedKeys() => Keys.Select(key => Regex
			.Replace(key, "@([0-9A-F]{4}|[0-9A-F]{3}|[0-9A-F]{2})",
				match => ((char)int.Parse(match.Groups[1].Value, NumberStyles.HexNumber)).ToString()).Replace('^', '\\'));

		#region Matching

		[Test]
		public void Keys_MatchOnlyTheirOwnText_HoweverTheyAreWritten([Values(1, ManyCopies)] int copies)
		{
			var random = new System.Random(copies);
			var keys = DecodedKeys().ToArray();

			CollectionAssert.AllItemsAreUnique(keys);

			foreach (var declared in keys)
			foreach (var flexible in new[] { false, true })
			{
				var tag = flexible ? "#flexible " : "";
				using var schema = TestUtils.CompileSchema($"[ {tag}{{ #optional {Spell(declared, random)}: #number }} ]");

				foreach (var key in keys)
				for (var spelling = 0; spelling < 3; spelling++)
				{
					var text = spelling == 0 ? Shortest(key) : Spell(key, random);
					var isDeclared = key == declared;

					// The declared type tells whether the key was matched
					AssertAll(in schema, $"{{{text}:1}}", copies,
						isDeclared || flexible ? JsonOperationError.None : JsonOperationError.UndeclaredObjectKey);
					AssertAll(in schema, $"{{{text}:true}}", copies,
						isDeclared ? JsonOperationError.ValueIsNotANumber :
						flexible ? JsonOperationError.None : JsonOperationError.UndeclaredObjectKey);
				}
			}
		}

		// All of them in one object: with a table, and next to keys it can't hold
		[Test]
		public void AllKeys_InOneObject_AreToldApart([Values(1, ManyCopies)] int copies)
		{
			var random = new System.Random(copies);
			var keys = DecodedKeys().ToArray();

			using var schema = TestUtils.CompileSchema(
				"[ { " + string.Join(", ", keys.Select((key, i) => $"{Spell(key, random)}: {(i % 2 == 0 ? "#number" : "#bool")}")) + " } ]");

			for (var round = 0; round < 40; round++)
			{
				var order = Enumerable.Range(0, keys.Length).OrderBy(_ => round == 0 ? 0 : random.Next()).ToArray();
				var wrong = round < 10 ? -1 : random.Next(keys.Length);
				var members = order.Select(i => $"{Spell(keys[i], random)}:{((i % 2 == 0) != (i == wrong) ? "1" : "true")}").ToList();
				var expected = wrong < 0 ? JsonOperationError.None :
					wrong % 2 == 0 ? JsonOperationError.ValueIsNotANumber : JsonOperationError.ValueIsNotABoolean;

				AssertAll(in schema, "{" + string.Join(",", members) + "}", copies, expected);

				if (wrong >= 0)
					continue;

				var missing = members.Where((_, i) => i != round).ToList();
				AssertAll(in schema, "{" + string.Join(",", missing) + "}", copies, JsonOperationError.MissingRequiredFields);

				// The same key once more, maybe written in another way
				var twice = order[round];
				members.Add($"{Spell(keys[twice], random)}:{(twice % 2 == 0 ? "1" : "true")}");
				AssertAll(in schema, "{" + string.Join(",", members) + "}", copies, JsonOperationError.DuplicateObjectKey);
			}
		}

		[TestCase(1)]
		[TestCase(ManyCopies)]
		public void KeyThatIsNoValidString_IsAnError(int copies)
		{
			const string schema = "#flexible { \"id\": #number }";

			foreach (var (key, expected) in new[]
			         {
				         ("a@01", JsonOperationError.UnescapedControlCharacter),
				         ("a^x", JsonOperationError.InvalidEscapeCharacter),
				         ("^u00g0", JsonOperationError.InvalidUnicodeEscapeCharacter),
				         ("^uD800", JsonOperationError.LoneSurrogateEscape),
				         ("a key of more than 15 units^x", JsonOperationError.InvalidEscapeCharacter)
			         })
			{
				var text = key.Replace("@01", ((char)1).ToString()).Replace('^', '\\');

				AssertAll(schema, $"{{\"id\":1,\"{text}\":1}}", copies, expected);
			}
		}

		[Test]
		public void KeyThatNeverEnds_IsAnError()
		{
			foreach (var key in new[] { "i", "id", "level-1", "@E9", "a^" })
			foreach (var padding in new[] { 0, 200 })
			{
				var text = key.Replace("@E9", ((char)0xE9).ToString()).Replace('^', '\\');

				using var schema = TestUtils.CompileSchema("#flexible { \"id\": #number }");
				AssertAll(in schema, new string(' ', padding) + "{\"" + text, 0, JsonOperationError.UnexpectedEndWhileParsingKey);
			}
		}

		#endregion

		#region In a schema

		[Test]
		public void SchemaKey_IsStoredDecoded()
		{
			using var schema = TestUtils.CompileSchema(Raw("{ 'a^u0062^n': #number, 'level-1': #bool, '': #any }"));

			var text = schema.Keys.ToArray();
			var keys = schema.Properties.ToArray().Select(key => Encoding.UTF8.GetString(text, key.KeyOffset, key.KeyLength));

			CollectionAssert.AreEqual(new[] { "ab" + (char)10, "level-1", "" }, keys);
		}

		[TestCase("{ 'ab': #number, 'a^u0062': #number }", JsonOperationError.DuplicatePropertyDeclaration, 17)]
		[TestCase("{ '': #number, '': #number }", JsonOperationError.DuplicatePropertyDeclaration, 15)]
		[TestCase("{ 'a^x': #number }", JsonOperationError.InvalidEscapeCharacter, 5)]
		[TestCase("{ '^uDC00': #number }", JsonOperationError.LoneSurrogateEscape, 3)]
		[TestCase("{ 'abc", JsonOperationError.UnexpectedEndWhileParsingKey, 6)]
		public void SchemaKey_ThatIsInvalidOrTwice_IsAnError(string schemaText, JsonOperationError expected, int position)
		{
			Assert.AreEqual(expected, SchemaCompilerTests.CompileError(Raw(schemaText), out var index));
			Assert.AreEqual(position, index);
		}

		// The importer looks for tags in the text, before it is parsed
		[Test]
		public void TagsInsideKeys_AreNoTags()
		{
			var text = Encoding.UTF8.GetBytes(Raw(
				"{ '#ref(No)': #ref(Yes), '^'#anchor(No)': #any, 'a': #anchor(Yes) #bool }") + new string((char)0, 8));
			var references = new UnsafeList<RangeInt>(8, Allocator.Temp);
			var anchors = new UnsafeList<RangeInt>(8, Allocator.Temp);

			JsonUtils.ExtractTags(text, ref references, ref anchors);

			Assert.AreEqual(1, references.Length);
			Assert.AreEqual(1, anchors.Length);
			Assert.AreEqual("Yes", Encoding.UTF8.GetString(text, references[0].start, references[0].length));
			Assert.AreEqual("Yes", Encoding.UTF8.GetString(text, anchors[0].start, anchors[0].length));
		}

		// Printed text is a schema again
		[Test]
		public void SchemaToString_WritesKeysThatCanBeRead()
		{
			var random = new System.Random(3);
			using var schema = TestUtils.CompileSchema(
				"{ " + string.Join(", ", DecodedKeys().Select(key => $"{Spell(key, random)}: #number")) + " }");

			var printed = Regex.Replace(JsonUtils.SchemaToString(in schema, null, null), "<[^>]*>", "");

			foreach (var key in DecodedKeys())
				StringAssert.Contains(Shortest(key) + ": ", printed);
		}

		#endregion

		// ' for a quote and ^ for a backslash
		private static string Raw(string text) => text.Replace('\'', '"').Replace('^', '\\');

		// Quoted, with the escapes JSON requires and no others
		private static string Shortest(string key)
		{
			var builder = new StringBuilder("\"");

			foreach (var c in key)
			{
				if (c < 0x20)
					AppendHex(builder, c, false);
				else if (c == '"' || c == '\\')
					builder.Append('\\').Append(c);
				else
					builder.Append(c);
			}

			return builder.Append('"').ToString();
		}

		// Quoted, and escaped at random where it can be
		private static string Spell(string key, System.Random random)
		{
			const string shortEscapes = "\"/bfnrt";
			var characters = new[] { (char)0x22, '/', (char)8, (char)12, (char)10, (char)13, (char)9 };
			var builder = new StringBuilder("\"");
			var often = random.Next(3) * 3;

			for (var i = 0; i < key.Length; i++)
			{
				var c = key[i];
				var isPair = char.IsHighSurrogate(c);
				var mustEscape = c < 0x20 || c == '"' || c == '\\';

				if (mustEscape == false && random.Next(10) >= often)
				{
					builder.Append(c);

					if (isPair)
						builder.Append(key[++i]);

					continue;
				}

				var shortEscape = Array.IndexOf(characters, c);

				if (random.Next(2) == 0 && (shortEscape >= 0 || c == '\\'))
				{
					builder.Append('\\').Append(c == '\\' ? '\\' : shortEscapes[shortEscape]);
					continue;
				}

				AppendHex(builder, c, random.Next(2) == 0);

				if (isPair)
					AppendHex(builder, key[++i], random.Next(2) == 0);
			}

			return builder.Append('"').ToString();
		}

		private static void AppendHex(StringBuilder builder, char c, bool upper) =>
			builder.Append('\\').Append('u').Append(((int)c).ToString(upper ? "X4" : "x4"));

		private static void AssertAll(string schemaText, string json, int copies, JsonOperationError expected)
		{
			using var schema = TestUtils.CompileSchema($"[ {schemaText} ]");

			AssertAll(in schema, json, copies, expected);
		}

		private static void AssertAll(in NativeJsonSchema schema, string json, int copies, JsonOperationError expected)
		{
			var document = copies == 0 ? json : "[" + string.Join(",", Enumerable.Repeat(json, copies)) + "]";
			using var context = new JsonValidationContext(8, 64, Allocator.Persistent);
			var mutableContext = context;

			JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(document), schema.AsView(), JsonValidationOptions.None,
				ref mutableContext, out var utf8);
			JsonValidator.ValidateSchemaUtf16(document, schema.AsView(), JsonValidationOptions.None, ref mutableContext,
				out var utf16);

			Assert.AreEqual(expected, utf8.ErrorCode, $"UTF-8 {json} x {copies}");
			Assert.AreEqual(expected, utf16.ErrorCode, $"UTF-16 {json} x {copies}");
		}
	}
}
