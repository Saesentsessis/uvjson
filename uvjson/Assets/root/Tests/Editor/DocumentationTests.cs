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
	/// <summary>The error codes in <c>Documentation~/JsonOperationError.md</c>, and every example in <c>SchemaFormat.md</c>.</summary>
	public class DocumentationTests
	{
		private static readonly string Page = File.ReadAllText(TestUtils.GetPackageFilePath("Documentation~/JsonOperationError.md"));

		private static readonly string FormatPage = File.ReadAllText(TestUtils.GetPackageFilePath("Documentation~/SchemaFormat.md")).Replace("\r", "");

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
