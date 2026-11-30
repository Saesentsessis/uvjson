using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Runtime;
using Unity.Collections;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// The <see cref="JsonValidator"/> entry points need no padding: every differential input is placed against a
	/// no-access page, at the end and at the start, in UTF-8 and UTF-16, through all four entry points. A read past
	/// either end crashes the run. Each result must also equal the one for the same input in an ordinary array.
	/// </summary>
	public class GuardPageTests
	{
		private const int MaxDepth = JsonValidationContext.DefaultMaxDepth;

		[OneTimeSetUp]
		public void RequireSupport() => GuardedMemory.RequireSupport();

		[Test]
		[TestCaseSource(typeof(SchemaValidationTwinTests), nameof(SchemaValidationTwinTests.Cases))]
		public void TwinCases(string schemaText, string json, bool expectedValid) => Run(schemaText, new[] { json });

		[TestCase("Data/Monkey.uvjsonschema", "Data/Monkey.json")]
		[TestCase("Data/Int64_array.uvjsonschema", "Data/Int64_array_x1024_full_range.json")]
		[TestCase("Data/Example.uvjsonschema", null)]
		public void Samples_EveryPrefixAndMutation(string schemaPath, string jsonPath)
		{
			var schemaText = File.ReadAllText(TestUtils.GetPackageFilePath(schemaPath));

			Run(schemaText, DifferentialInputs.PrefixesAndMutations(DifferentialInputs.ReadSample(jsonPath)));
		}

		[Test]
		public void BlockBoundaries()
		{
			var groups = new Dictionary<string, List<string>>();

			foreach (var (schemaText, json) in DifferentialInputs.BlockBoundaries())
			{
				if (groups.TryGetValue(schemaText, out var jsons) == false)
					groups.Add(schemaText, jsons = new List<string>());

				jsons.Add(json);
			}

			foreach (var group in groups)
				Run(group.Key, group.Value);
		}

		[Test]
		public void NonAsciiAndEscapes() =>
			Run("#flexible { \"text\": #string }", DifferentialInputs.NonAsciiAndEscapes);

		[Test]
		public void EmptyAndWhitespace() => Run("#flexible {}", new[] { "", " ", "\n\t ", "{", "[" });

		private static unsafe void Run(string schemaText, IEnumerable<string> jsons)
		{
			using var schema = TestUtils.CompileSchema(schemaText);
			var view = schema.AsView();
			var context = JsonValidationContext.ForSchema(view, MaxDepth, Allocator.Persistent);

			try
			{
				GuardedMemory memory = null;

				try
				{
					foreach (var json in jsons)
					{
						var utf8 = Encoding.UTF8.GetBytes(json);
						var capacity = Math.Max(utf8.Length, json.Length * 2);

						if (memory == null || capacity > memory.Capacity)
						{
							memory?.Dispose();
							memory = new GuardedMemory(Math.Max(capacity, 4096));
						}

						foreach (var options in new[] { JsonValidationOptions.None, JsonValidationOptions.AllowEmpty })
						{
							RunUtf8(memory.PlaceAtEnd(utf8), utf8, json, view, options, ref context);
							RunUtf8(memory.PlaceAtStart(utf8), utf8, json, view, options, ref context);
							RunUtf16(memory.PlaceAtEnd(json), json, view, options, ref context);
							RunUtf16(memory.PlaceAtStart(json), json, view, options, ref context);
						}
					}
				}
				finally
				{
					memory?.Dispose();
				}
			}
			finally
			{
				context.Dispose();
			}
		}

		private static unsafe void RunUtf8(byte* guarded, byte[] utf8, string json, in JsonSchemaView view,
			JsonValidationOptions options, ref JsonValidationContext context)
		{
			JsonValidator.ValidateUtf8(guarded, utf8.Length, options, ref context, out var structural);
			JsonValidator.ValidateSchemaUtf8(guarded, utf8.Length, view, options, ref context, out var schema);

			JsonValidator.ValidateUtf8(utf8, options, ref context, out var expectedStructural);
			JsonValidator.ValidateSchemaUtf8(utf8, view, options, ref context, out var expectedSchema);

			AssertSame(expectedStructural, structural, "structural UTF-8", json);
			AssertSame(expectedSchema, schema, "schema UTF-8", json);
		}

		private static unsafe void RunUtf16(ushort* guarded, string json, in JsonSchemaView view,
			JsonValidationOptions options, ref JsonValidationContext context)
		{
			JsonValidator.ValidateUtf16(guarded, json.Length, options, ref context, out var structural);
			JsonValidator.ValidateSchemaUtf16(guarded, json.Length, view, options, ref context, out var schema);

			JsonValidator.ValidateUtf16(json, options, ref context, out var expectedStructural);
			JsonValidator.ValidateSchemaUtf16(json, view, options, ref context, out var expectedSchema);

			AssertSame(expectedStructural, structural, "structural UTF-16", json);
			AssertSame(expectedSchema, schema, "schema UTF-16", json);
		}

		private static void AssertSame(in JsonOperationResult expected, in JsonOperationResult actual, string label,
			string json)
		{
			if (expected.ErrorCode == actual.ErrorCode && expected.CharacterIndex == actual.CharacterIndex &&
			    expected.ErrorMetadata == actual.ErrorMetadata)
				return;

			Assert.Fail($"{label}: in an array {expected.ErrorCode} at {expected.CharacterIndex}, against a guard page " +
			            $"{actual.ErrorCode} at {actual.CharacterIndex}. Input: {json}");
		}
	}
}
