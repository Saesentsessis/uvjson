using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>The error codes in <c>Documentation~/JsonOperationError.md</c>, every example in <c>SchemaFormat.md</c>, and the README.</summary>
	public class DocumentationTests
	{
		private static readonly string Page = File.ReadAllText(TestUtils.GetPackageFilePath("Documentation~/JsonOperationError.md"));

		private static readonly string FormatPage = File.ReadAllText(TestUtils.GetPackageFilePath("Documentation~/SchemaFormat.md")).Replace("\r", "");

		private static readonly string Readme = File.ReadAllText(TestUtils.GetPackageFilePath("README.md")).Replace("\r", "");

		// Tables with these columns, up to the first line that is no row
		private static IEnumerable<string[]> Rows(string header)
		{
			foreach (Match table in Regex.Matches(FormatPage, "^" + Regex.Escape(header) + @"\n\|[-|]+\n((?:\|.*\n)+)", RegexOptions.Multiline))
			{
				foreach (var row in table.Groups[1].Value.Split('\n').Where(line => line.Length > 0))
					yield return row.Trim('|').Split('|');
			}
		}

		private static string[] CodeIn(string cell) => Regex.Matches(cell, "`([^`]+)`").Select(match => match.Groups[1].Value).ToArray();

		private static IEnumerable<TestCaseData> FormatExamples()
		{
			var rows = Rows("| Schema | Valid | Invalid |").ToList();

			foreach (var row in rows)
				yield return new TestCaseData(CodeIn(row[0]).Single(), CodeIn(row[1]), CodeIn(row[2])).SetName("Format_" + row[0].Trim(' ', '`'));
		}

		[TestCaseSource(nameof(FormatExamples))]
		public void FormatExample_IsTrue(string schemaText, string[] valid, string[] invalid)
		{
			Assert.IsNotEmpty(valid);
			Assert.IsNotEmpty(invalid);
			using var schema = TestUtils.CompileSchema(schemaText);

			foreach (var json in valid.Concat(invalid))
			{
				var context = JsonValidationContext.ForSchema(schema.AsView(), JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);
				JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(json), schema.AsView(), JsonValidationOptions.None, ref context, out var utf8);
				JsonValidator.ValidateSchemaUtf16(json, schema.AsView(), JsonValidationOptions.None, ref context, out var utf16);
				context.Dispose();

				Assert.AreEqual(valid.Contains(json), utf8.ErrorCode == JsonOperationError.None, $"{json}: {utf8.ToString(json)}");
				Assert.AreEqual(utf8.ErrorCode, utf16.ErrorCode, json);
			}
		}

		[Test]
		public void FormatPage_HasExamplesOfEverything()
		{
			Assert.Greater(FormatExamples().Count(), 35);

			// The larger examples stand on their own
			var blocks = Regex.Matches(FormatPage, "^```\n(.*?)^```", RegexOptions.Multiline | RegexOptions.Singleline);
			Assert.AreEqual(2, blocks.Count);

			foreach (Match block in blocks)
				TestUtils.CompileSchema(block.Groups[1].Value).Dispose();

			var errors = Rows("| Schema | Why it is an error |").ToList();
			Assert.Greater(errors.Count, 10);

			foreach (var row in errors)
				Assert.Throws<InvalidDataException>(() => TestUtils.CompileSchema(CodeIn(row[0]).Single()).Dispose(), row[0]);
		}

		// What each schema of the README's table is said to accept, and what it doesn't
		private static readonly (string Schema, string[] Valid, string[] Invalid)[] ReadmeSchemas =
		{
			("#bool", new[] { "true", "false" }, new[] { "null", "1" }),
			("#string", new[] { "\"a\"" }, new[] { "\"\"", "null" }),
			("#string(empty: true)", new[] { "\"\"", "\"a\"" }, new[] { "null" }),
			("#string(min: 3, max: 32)", new[] { "\"abc\"", "\"abcdefghijklmnopqrstuvwxyzabcdef\"" }, new[] { "\"ab\"", "\"abcdefghijklmnopqrstuvwxyzabcdefg\"" }),
			("#number", new[] { "-9223372036854775808", "9223372036854775807" }, new[] { "9223372036854775808", "1.5" }),
			("#number(min: 0, max: 100)", new[] { "0", "100" }, new[] { "-1", "101" }),
			("#decimal", new[] { "1", "-0.5", "1e300" }, new[] { "1e400", "\"1\"" }),
			("#decimal(min: -1.5)", new[] { "-1.5", "3" }, new[] { "-1.6" }),
			("#any", new[] { "null", "[1, {}]" }, new[] { "x" }),
			("#nullable #string", new[] { "null", "\"a\"" }, new[] { "\"\"", "1" }),
			("[ #number ]", new[] { "[]", "[1, 1]" }, new[] { "[1.5]", "1" }),
			("#unique [ #number ]", new[] { "[]", "[1, 2]" }, new[] { "[1, 2, 1]" }),
			("#unique(id) [ { \"id\": #number } ]", new[] { "[{\"id\": 1}, {\"id\": 2}]" }, new[] { "[{\"id\": 1}, {\"id\": 1}]" }),
			("{ \"id\": #number, \"name\": #string }", new[] { "{\"name\": \"a\", \"id\": 1}" }, new[] { "{\"id\": 1}", "{\"id\": 1, \"name\": \"a\", \"x\": 1}", "{\"id\": 1, \"name\": \"a\", \"id\": 1}" }),
			("{ \"id\": #number, #optional \"name\": #string }", new[] { "{\"id\": 1}", "{\"id\": 1, \"name\": \"a\"}" }, new[] { "{\"name\": \"a\"}" }),
			("#flexible { \"id\": #number }", new[] { "{\"id\": 1}", "{\"x\": [], \"id\": 1, \"y\": 2}" }, new[] { "{\"x\": 1}" }),
			("#anchor(Point) { \"x\": #number }", new[] { "{\"x\": 1}" }, new[] { "{}" }),
			("#ref(Point)", new[] { "{\"x\": 1}" }, new[] { "{}" }),
			("#number(min: 0, max: 18446744073709551615)", new[] { "0", "18446744073709551615" }, new[] { "-1", "18446744073709551616" })
		};

		[Test]
		public void Readme_SchemasAcceptWhatItSays()
		{
			var table = Regex.Match(Readme, @"^\| In the schema \| Accepts \|\n\|[-|]+\n((?:\|.*\n)+)", RegexOptions.Multiline).Groups[1].Value;
			var schemas = table.Split('\n').Where(line => line.Length > 0).Select(line => CodeIn(line)[0]).ToList();
			schemas.Add(Regex.Match(Readme, @"`(#number\([^`]*\d{20}\))`").Groups[1].Value);

			CollectionAssert.AreEqual(schemas, ReadmeSchemas.Select(schema => schema.Schema));

			foreach (var (schema, valid, invalid) in ReadmeSchemas)
			{
				// A reference needs the part it refers to
				var isReference = schema == "#ref(Point)";
				var text = isReference ? "{ \"a\": #anchor(Point) { \"x\": #number }, \"b\": #ref(Point) }" : schema;

				string Document(string json) => isReference ? $"{{\"a\": {{\"x\": 1}}, \"b\": {json}}}" : json;

				FormatExample_IsTrue(text, valid.Select(Document).ToArray(), invalid.Select(Document).ToArray());
			}
		}

		[Test]
		public void Readme_ErrorMessage_IsTheRealOne()
		{
			var blocks = Regex.Matches(Readme, "^```\n(.*?)^```", RegexOptions.Multiline | RegexOptions.Singleline);
			using var schema = TestUtils.CompileSchema(blocks[0].Groups[1].Value);
			var context = JsonValidationContext.ForSchema(schema.AsView(), JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);

			// The tip about contexts: this schema needs only the depth's memory
			Assert.AreEqual(0, context.SeenCapacity);

			JsonOperationResult Validate(string json)
			{
				JsonValidator.ValidateSchemaUtf16(json, schema.AsView(), JsonValidationOptions.None, ref context, out var result);
				return result;
			}

			const string document = "{\n\t\"version\": \"1.0\",\n\t\"maxPlayers\": 128,\n\t\"dropRate\": 0.5,\n\t\"maps\": [ \"desert\" ]\n}";
			const string incomplete = "{\n\t\"version\":\n\t\"1.0\"\n\n}";

			Assert.AreEqual(blocks[1].Groups[1].Value.Trim(), Validate(document).ToString(document));
			Assert.AreEqual(JsonOperationError.None, Validate(document.Replace("128", "64")).ErrorCode);
			StringAssert.Contains($"`{Validate(incomplete).ToString(incomplete, schema.AsView()).Split(new[] { ": " }, 2, StringSplitOptions.None).Last()}`", Readme);

			context.Dispose();
		}

		[Test]
		public void Readme_Links_LeadSomewhere()
		{
			const string manual = "https://github.com/Saesentsessis/uvjson/blob/main/uvjson/Assets/root/Documentation~/";
			var pages = Regex.Matches(Readme, @"\]\(" + Regex.Escape(manual) + @"([^)]+)\)");
			Assert.Greater(pages.Count, 2);

			foreach (Match page in pages)
				Assert.IsTrue(File.Exists(TestUtils.GetPackageFilePath("Documentation~/" + page.Groups[1].Value)), page.Value);

			foreach (Match link in Regex.Matches(Readme, @"\]\(#([^)]+)\)"))
				CollectionAssert.Contains(HeadingsOf(Readme), link.Groups[1].Value);

			// And from the manual to a heading here
			foreach (var file in Directory.GetFiles(TestUtils.GetPackageFilePath("Documentation~"), "*.md"))
			{
				foreach (Match link in Regex.Matches(File.ReadAllText(file), @"github\.com/Saesentsessis/uvjson#([\w-]+)"))
				{
					if (link.Groups[1].Value != "readme")
						CollectionAssert.Contains(HeadingsOf(Readme), link.Groups[1].Value, Path.GetFileName(file));
				}
			}
		}

		// Links to other pages, and to headings in them
		[Test]
		public void Links_LeadSomewhere()
		{
			var folder = TestUtils.GetPackageFilePath("Documentation~");
			var pages = Directory.GetFiles(folder, "*.md").ToDictionary(Path.GetFileName, File.ReadAllText);
			var links = 0;

			foreach (var (name, text) in pages.Select(page => (page.Key, page.Value)))
			{
				foreach (Match link in Regex.Matches(text, @"\]\((?!https?:)([^)#]*)(?:#([^)]+))?\)"))
				{
					var target = link.Groups[1].Length == 0 ? name : link.Groups[1].Value;
					Assert.IsTrue(pages.ContainsKey(target), $"{name}: {link.Value}");
					links++;

					if (link.Groups[2].Success)
						CollectionAssert.Contains(HeadingsOf(pages[target]), link.Groups[2].Value, $"{name}: {link.Value}");
				}
			}

			Assert.Greater(links, 50);

			foreach (var page in pages.Keys.Where(page => page != "TableOfContents.md" && page != "index.md"))
			{
				StringAssert.Contains($"({page})", pages["TableOfContents.md"]);
				StringAssert.Contains($"({page})", pages["index.md"]);
			}
		}

		// As GitHub names them
		private static string[] HeadingsOf(string text)
		{
			return Regex.Matches(text, @"^#+ (.*?)\r?$", RegexOptions.Multiline)
				.Select(heading => Regex.Replace(heading.Groups[1].Value.ToLowerInvariant(), @"[^\w\- ]", "").Replace(' ', '-')).ToArray();
		}

		private static IEnumerable<TestCaseData> Examples()
		{
			foreach (Match row in Regex.Matches(Page, @"^\| `(\w+)` \| 0x\w+ \|.*\| (?:`([^`]+)`(?: against `([^`]+)`)?) \|\r?$", RegexOptions.Multiline))
			{
				var code = (JsonOperationError)Enum.Parse(typeof(JsonOperationError), row.Groups[1].Value);
				var isSchema = code == JsonOperationError.FoundUnresolvedReference || (int)code >> 8 == 8;

				yield return new TestCaseData(code, isSchema ? null : row.Groups[2].Value, isSchema ? row.Groups[2].Value : row.Groups[3].Value)
					.SetName($"Example_{code}");
			}
		}

		[TestCaseSource(nameof(Examples))]
		public void Example_GivesItsCode(JsonOperationError code, string input, string schemaText)
		{
			if (input == null)
			{
				var error = Assert.Throws<InvalidDataException>(() => TestUtils.CompileSchema(schemaText).Dispose());
				StringAssert.StartsWith(MessageStart(code), error.Message);
				return;
			}

			var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);
			var schema = default(NativeJsonSchema);

			try
			{
				if (schemaText.Length == 0)
				{
					Check(input, default, ref context, code);
					return;
				}

				schema = TestUtils.CompileSchema(schemaText);
				Check(input, schema.AsView(), ref context, code);
			}
			finally
			{
				schema.Dispose();
				context.Dispose();
			}
		}

		[Test]
		public void EveryCode_IsDescribed_WithItsValue()
		{
			var rows = Regex.Matches(Page, @"^\| `(\w+)` \| 0x(\w+) \|", RegexOptions.Multiline)
				.ToDictionary(row => row.Groups[1].Value, row => Convert.ToInt32(row.Groups[2].Value, 16));
			var reserved = Regex.Match(Page, @"## Reserved(.*?)## ", RegexOptions.Singleline).Groups[1].Value;

			foreach (JsonOperationError code in Enum.GetValues(typeof(JsonOperationError)))
			{
				if (rows.TryGetValue(code.ToString(), out var value))
					Assert.AreEqual((int)code, value, code.ToString());
				else
					StringAssert.Contains($"`{code}`", reserved);
			}
		}

		private static void Check(string input, in JsonSchemaView schema, ref JsonValidationContext context, JsonOperationError code)
		{
			JsonOperationResult result;

			if (schema.IsCreated)
				JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(input), schema, JsonValidationOptions.None, ref context, out result);
			else
				JsonValidator.ValidateUtf8(Encoding.UTF8.GetBytes(input), JsonValidationOptions.None, ref context, out result);

			Assert.AreEqual(code, result.ErrorCode, result.ToString(input));
		}

		// The part of a message before the name that it can end with
		private static string MessageStart(JsonOperationError code)
		{
			var arguments = new object[] { code, 0, (ushort)0, 0ul };
			var result = Activator.CreateInstance(typeof(JsonOperationResult), BindingFlags.Instance | BindingFlags.NonPublic, null, arguments, null);

			return result.ToString().Replace(" (index 0)", "").TrimEnd('.');
		}
	}
}
