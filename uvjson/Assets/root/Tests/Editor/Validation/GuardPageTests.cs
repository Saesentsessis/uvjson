using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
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
		public void TwinCases(string schemaText, string json, bool expectedValid)
		{
			// Most are too short for the two-stage validator without the spaces
			var spaces = new string(' ', JsonValidator.TwoStageMinimumLength);

			Run(schemaText, new[] { json, json + spaces, spaces + json });
		}

		[TestCase("Data/Monkey.uvjsonschema", "Data/Monkey.json")]
		[TestCase("Data/Int64_array.uvjsonschema", "Data/Int64_array_x1024_full_range.json")]
		[TestCase("Data/Example.uvjsonschema", null)]
		public void Samples_EveryPrefixAndMutation(string schemaPath, string jsonPath)
		{
			var schemaText = File.ReadAllText(TestUtils.GetSamplePath(schemaPath));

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

		// Keys are compared 16 bytes at a time, near the end of the input too
		[Test]
		public void RepeatedObjects_AreReadUpToTheEnd()
		{
			var random = new System.Random(5);
			var jsons = Enumerable.Range(0, 400).Select(_ => RepeatedObjects.Document(random, out var _).TrimEnd(']'));
			var ends = Enumerable.Range(1, 40).Select(length =>
				"[" + string.Join(",", Enumerable.Repeat($"{{\"a\":1,\"{new string('k', length)}\":1}}", 12)));

			Run("[ #flexible {} ]", jsons.Concat(ends).SelectMany(json => new[] { json, json + "]", json.TrimEnd('}', '1', ':') }).ToList());
		}

		[Test]
		public void EmptyAndWhitespace() => Run("#flexible {}", new[] { "", " ", "\n\t ", "{", "[" });

		// The other side of a key comparison: no read past the padding of the schema's key block
		[Test]
		public unsafe void KeyBlock_IsReadUpToItsPaddingOnly([Values(1, 40)] int copies,
			[Values(false, true)] bool withTables)
		{
			using var memory = new GuardedMemory(4096);
			var context = new JsonValidationContext(MaxDepth, Allocator.Persistent);

			try
			{
				for (var length = 1; length <= 40; length++)
				{
					var key = new string('k', length);
					using var schema = TestUtils.CompileSchema($"[ {{ \"{key}\": #number }} ]");
					var view = schema.AsView();
					var keys = memory.PlaceAtEnd(new ReadOnlySpan<byte>(view.Keys,
						view.KeyByteCount + NativeJsonSchema.KeyPaddingBytes));
					var guarded = new JsonSchemaView(view.Nodes, view.NodeCount, view.Properties, view.PropertyCount, keys,
						view.KeyByteCount, withTables ? view.KeyTables : null);

					foreach (var (name, expected) in new[]
					         {
						         (key, JsonOperationError.None),
						         (key + "k", JsonOperationError.UndeclaredObjectKey),
						         (key.Substring(1) + "x", JsonOperationError.UndeclaredObjectKey)
					         })
					{
						var json = "[" + string.Join(",", Enumerable.Repeat($"{{\"{name}\":1}}", copies)) + "]";

						JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(json), guarded, JsonValidationOptions.None,
							ref context, out var utf8);
						JsonValidator.ValidateSchemaUtf16(json, guarded, JsonValidationOptions.None, ref context,
							out var utf16);

						Assert.AreEqual(expected, utf8.ErrorCode, json);
						Assert.AreEqual(expected, utf16.ErrorCode, json);
					}
				}
			}
			finally
			{
				context.Dispose();
			}
		}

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

						foreach (var options in new[]
						         {
							         JsonValidationOptions.None, JsonValidationOptions.AllowEmpty, JsonValidationOptions.RejectDuplicateKeys
						         })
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
