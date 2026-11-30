using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Runtime;
using Saesentsessis.Json.Schema.Validation.Core;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// Holds the two-stage schema validator (<see cref="TwoStageSchemaValidator{TUnits,TSource}"/>, step 4f) to the step 3
	/// one (<see cref="SchemaValidator{TUnits}"/>): same error code, position, metadata and token length on every input,
	/// in both encodings, under Burst and as managed code.
	/// </summary>
	public unsafe class TwoStageSchemaVsGenericTests
	{
		private const int MaxDepth = JsonValidationContext.DefaultMaxDepth;

		private const string Mutations = "\"\\{}[],:-+.0159eEnutfx \t";

		[Test]
		[TestCaseSource(typeof(SchemaValidationTwinTests), nameof(SchemaValidationTwinTests.Cases))]
		public void TwinCases_Match(string schemaText, string json, bool expectedValid)
		{
			using var schema = TestUtils.CompileSchema(schemaText);

			AssertAllMatch(schema.AsView(), json, false, MaxDepth);
		}

		[TestCase("Data/Monkey.uvjsonschema", "Data/Monkey.json")]
		[TestCase("Data/Int64_array.uvjsonschema", "Data/Int64_array_x1024_full_range.json")]
		[TestCase("Data/Example.uvjsonschema", null)]
		public void Samples_EveryPrefixAndMutation_Match(string schemaPath, string jsonPath)
		{
			using var schema = TestUtils.CompileSchema(File.ReadAllText(TestUtils.GetPackageFilePath(schemaPath)));
			var view = schema.AsView();

			foreach (var json in DifferentialInputs.PrefixesAndMutations(DifferentialInputs.ReadSample(jsonPath)))
				AssertAllMatch(view, json, false, MaxDepth);
		}

		[Test]
		public void BlockBoundaries_Match()
		{
			var schemas = new Dictionary<string, NativeJsonSchema>();

			try
			{
				foreach (var (schemaText, json) in DifferentialInputs.BlockBoundaries())
				{
					if (schemas.TryGetValue(schemaText, out var schema) == false)
						schemas.Add(schemaText, schema = TestUtils.CompileSchema(schemaText));

					AssertAllMatch(schema.AsView(), json, false, MaxDepth);
				}
			}
			finally
			{
				foreach (var schema in schemas.Values)
					schema.Dispose();
			}
		}

		[Test]
		public void NonAsciiAndEscapes_Match()
		{
			using var schema = TestUtils.CompileSchema("#flexible { \"text\": #string }");

			foreach (var json in DifferentialInputs.NonAsciiAndEscapes)
				AssertAllMatch(schema.AsView(), json, false, MaxDepth);
		}

		[TestCase("#flexible {}", "[[[[[[1]]]]]]")]
		[TestCase("#flexible {}", "{\"a\": {\"b\": {\"c\": [1, {\"d\": null}]}}}")]
		[TestCase("#flexible { \"a\": #flexible {} }", "{\"a\": {\"b\": {\"c\": [1, {\"d\": null}]}}, \"x\": [[[]]]}")]
		[TestCase("[[[[ #number ]]]]", "[[[[1, 2]], [[3]]]]")]
		[TestCase("[[[[ #number ]]]]", "[[[[1,")]
		[TestCase("{ \"a\": { \"a\": { \"a\": { \"a\": #bool } } } }", "{\"a\":{\"a\":{\"a\":{\"a\":true}}}}")]
		[TestCase("{ \"a\": { \"a\": { \"a\": { \"a\": #bool } } } }", "{\"a\":{\"a\":{\"a\":")]
		[TestCase("#number", "  42  ")]
		[TestCase("#string", "\"x\"")]
		[TestCase("#flexible {}", "")]
		[TestCase("#flexible {}", "  \n ")]
		public void DepthAndEmptyInput_Match(string schemaText, string json)
		{
			using var schema = TestUtils.CompileSchema(schemaText);

			for (var maxDepth = 1; maxDepth <= 8; maxDepth++)
			{
				AssertAllMatch(schema.AsView(), json, false, maxDepth);
				AssertAllMatch(schema.AsView(), json, true, maxDepth);
			}
		}

		[TestCase(64)]
		[TestCase(70)]
		[TestCase(130)]
		public void WideObjects_Match(int propertyCount)
		{
			// Every third property optional. At the root, in an array, and nested so wide seen-sets stack in the
			// scratch
			var wide = WideSchema(propertyCount);
			var all = Enumerable.Range(0, propertyCount).ToList();

			var documents = new List<string>
			{
				WideJson(all.AsEnumerable().Reverse()),
				WideJson(all.Where(i => i != 0)),
				WideJson(all.Where(i => i != 63)),
				WideJson(all.Where(i => i != propertyCount - 1)),
				WideJson(all.Where(i => i % 3 != 2)),
				WideJson(all.Append(propertyCount / 2)),
				WideJson(all.Append(propertyCount - 1)),
				"[" + WideJson(all) + ", " + WideJson(all.Where(i => i != 64)) + "]"
			};

			documents.Add("{\"x\": " + documents[0] + ", \"y\": [" + documents[1] + ", " + documents[0] + "]}");

			foreach (var schemaText in new[] { wide, "[ " + wide + " ]", "{ \"x\": " + wide + ", \"y\": [ " + wide + " ] }" })
			{
				using var schema = TestUtils.CompileSchema(schemaText);
				var view = schema.AsView();

				foreach (var json in documents)
				{
					AssertAllMatch(view, json, false, MaxDepth);

					// With no scratch, and with room for one wide object only
					AssertAllMatch(view, json, false, MaxDepth, 0);
					AssertAllMatch(view, json, false, MaxDepth, (propertyCount + 63) / 64);
				}
			}
		}

		[Test]
		public void ConformanceCorpus_Match()
		{
			var folder = ConformanceTests.FindCorpus();

			if (folder == null)
				Assert.Ignore("JSONTestSuite corpus not found.");

			// Skip mode under a flexible root, and a typed schema that most files fail early or late
			using var flexible = TestUtils.CompileSchema("#flexible {}");
			using var typed = TestUtils.CompileSchema("[ #flexible {} ]");
			var strictUtf8 = new UTF8Encoding(false, true);

			foreach (var path in Directory.GetFiles(folder, "*.json"))
			{
				var bytes = File.ReadAllBytes(path);
				string text;

				try
				{
					text = strictUtf8.GetString(bytes);
				}
				catch (ArgumentException)
				{
					text = null;
				}

				AssertAllMatch(flexible.AsView(), bytes, text, false, MaxDepth, -1, Path.GetFileName(path));
				AssertAllMatch(typed.AsView(), bytes, text, false, MaxDepth, -1, Path.GetFileName(path));
			}
		}

		[Test]
		public void RandomSchemasAndDocuments_Match()
		{
			var random = new Random(97531);
			int[] depths = { 1, 2, 3, 5, MaxDepth };
			var codes = new HashSet<JsonOperationError>();
			var valid = 0;
			var total = 0;

			for (var s = 0; s < 300; s++)
			{
				var root = RandomSchema(random, 0);
				using var schema = TestUtils.CompileSchema(root.ToText());
				var view = schema.AsView();

				for (var d = 0; d < 15; d++)
				{
					var builder = new StringBuilder();
					root.AppendDocument(builder, random, d == 0 ? 0.0 : 0.1);

					var json = d == 0 ? builder.ToString() : Mutate(builder.ToString(), random);
					var code = AssertAllMatch(view, json, random.Next(4) == 0, depths[random.Next(depths.Length)]);

					codes.Add(code);
					valid += code == JsonOperationError.None ? 1 : 0;
					total++;
				}
			}

			// The generator must reach far into the documents, not fail them all the same way
			Assert.GreaterOrEqual(codes.Count, 20, "Distinct verdicts: " + string.Join(", ", codes));
			Assert.Greater(valid, total / 10, $"{valid} of {total} documents valid");
		}

		#region Checking

		/// <returns>The verdict on the UTF-8 input.</returns>
		private static JsonOperationError AssertAllMatch(in JsonSchemaView schema, string json, bool canBeEmpty,
			int maxDepth, int scratchWords = -1)
		{
			return AssertAllMatch(schema, Encoding.UTF8.GetBytes(json), json, canBeEmpty, maxDepth, scratchWords, null);
		}

		/// <param name="utf16">The same text for UTF-16, or null to run UTF-8 only.</param>
		/// <param name="scratchWords">Scratch for both validators; -1 sizes it with <c>ScratchWordsFor</c>.</param>
		private static JsonOperationError AssertAllMatch(in JsonSchemaView schema, byte[] utf8, string utf16,
			bool canBeEmpty, int maxDepth, int scratchWords, string label)
		{
			if (scratchWords < 0)
				scratchWords = JsonValidationContext.ScratchWordsFor(schema, maxDepth);

			var stack = new byte[maxDepth * JsonValidationContext.FrameBytes];
			var scratch = new ulong[Math.Max(1, scratchWords)];
			var expectedUtf8 = Reference(schema, utf8, null, canBeEmpty, maxDepth, scratchWords);
			var expectedUtf16 = utf16 != null ? Reference(schema, null, utf16, canBeEmpty, maxDepth, scratchWords) : default;

			fixed (byte* utf8Data = utf8)
			fixed (char* utf16Data = utf16)
			fixed (byte* stackData = stack)
			fixed (ulong* scratchData = scratch)
			{
				foreach (var isUtf16 in new[] { false, true })
				{
					if (isUtf16 && utf16 == null)
						continue;

					foreach (var burst in new[] { true, false })
					{
						var actual = JsonOperationResult.Succeeded;
						var ranManaged = 0;

						var job = new ValidateJob
						{
							Data = isUtf16 ? (byte*)utf16Data : utf8Data,
							Length = isUtf16 ? utf16.Length : utf8.Length,
							IsUtf16 = isUtf16,
							Nodes = schema.Nodes,
							NodeCount = schema.NodeCount,
							Properties = schema.Properties,
							PropertyCount = schema.PropertyCount,
							CanBeEmpty = canBeEmpty,
							MaxDepth = maxDepth,
							Stack = stackData,
							Scratch = scratchData,
							ScratchWords = scratchWords,
							Result = &actual,
							RanManaged = &ranManaged
						};

						if (burst)
						{
							job.Run();
							Assert.AreEqual(0, ranManaged, "The validation job ran as managed code: is Burst compiled?");
						}
						else
						{
							job.Execute();
						}

						var expected = isUtf16 ? expectedUtf16 : expectedUtf8;

						if (expected.ErrorCode == actual.ErrorCode && expected.CharacterIndex == actual.CharacterIndex &&
						    expected.ErrorMetadata == actual.ErrorMetadata && expected.TokenLength == actual.TokenLength)
							continue;

						Assert.Fail($"{(isUtf16 ? "UTF-16" : "UTF-8")} {(burst ? "Burst" : "managed")}, maxDepth " +
						            $"{maxDepth}, scratch {scratchWords}, canBeEmpty {canBeEmpty}: step 3 " +
						            $"{expected.ErrorCode} at {expected.CharacterIndex} (meta {expected.ErrorMetadata}), " +
						            $"two-stage {actual.ErrorCode} at {actual.CharacterIndex} (meta {actual.ErrorMetadata}). " +
						            $"Input: {label ?? Describe(utf8)}");
					}
				}
			}

			return expectedUtf8.ErrorCode;
		}

		private static string Describe(byte[] input)
		{
			var text = Encoding.UTF8.GetString(input);
			return text.Length <= 300 ? text : text.Substring(0, 300) + $"… ({input.Length} bytes)";
		}

		private static JsonOperationResult Reference(in JsonSchemaView schema, byte[] utf8, string utf16,
			bool canBeEmpty, int maxDepth, int scratchWords)
		{
			var result = JsonOperationResult.Succeeded;
			var scratch = new ulong[Math.Max(1, scratchWords)];

			fixed (ulong* scratchData = scratch)
			{
				if (utf16 == null)
				{
					fixed (byte* ptr = utf8)
						new SchemaValidator<Utf8CodeUnits>(ptr, utf8.Length, schema, canBeEmpty, maxDepth, scratchData,
							scratchWords, &result).Run();
				}
				else
				{
					fixed (char* ptr = utf16)
						new SchemaValidator<Utf16CodeUnits>((byte*)ptr, utf16.Length, schema, canBeEmpty, maxDepth,
							scratchData, scratchWords, &result).Run();
				}
			}

			return result;
		}

		[BurstCompile(CompileSynchronously = true, DisableSafetyChecks = true)]
		internal struct ValidateJob : IJob
		{
			[NativeDisableUnsafePtrRestriction] public byte* Data;
			public int Length;
			public bool IsUtf16;
			[NativeDisableUnsafePtrRestriction] public RuntimeJsonSchemaNode* Nodes;
			public int NodeCount;
			[NativeDisableUnsafePtrRestriction] public RuntimeJsonSchemaProperty* Properties;
			public int PropertyCount;
			public bool CanBeEmpty;
			public int MaxDepth;
			[NativeDisableUnsafePtrRestriction] public byte* Stack;
			[NativeDisableUnsafePtrRestriction] public ulong* Scratch;
			public int ScratchWords;
			[NativeDisableUnsafePtrRestriction] public JsonOperationResult* Result;
			[NativeDisableUnsafePtrRestriction] public int* RanManaged;

			public void Execute()
			{
				MarkManaged();
				*Result = JsonOperationResult.Succeeded;

				var schema = new JsonSchemaView(Nodes, NodeCount, Properties, PropertyCount);

				if (IsUtf16)
					new TwoStageSchemaValidator<Utf16CodeUnits, JsonStructuralIndexSource<Utf16CodeUnits>>(Data, Length,
						schema, CanBeEmpty, MaxDepth, Stack, Scratch, ScratchWords, Result).Run();
				else
					new TwoStageSchemaValidator<Utf8CodeUnits, JsonStructuralIndexSource<Utf8CodeUnits>>(Data, Length,
						schema, CanBeEmpty, MaxDepth, Stack, Scratch, ScratchWords, Result).Run();
			}

			[BurstDiscard]
			private void MarkManaged() => *RanManaged = 1;
		}

		#endregion

		#region Wide objects

		private static string WideSchema(int propertyCount)
		{
			var properties = Enumerable.Range(0, propertyCount)
				.Select(i => (i % 3 == 2 ? "#optional " : "") + $"\"p{i}\": #number");

			return "{ " + string.Join(", ", properties) + " }";
		}

		private static string WideJson(IEnumerable<int> keys) =>
			"{" + string.Join(", ", keys.Select(i => $"\"p{i}\": {i}")) + "}";

		#endregion

		#region Random schemas and documents

		private abstract class SchemaNode
		{
			public abstract string ToText();

			/// <param name="wrong">Chance, at each value, of writing something the schema rejects.</param>
			public abstract void AppendDocument(StringBuilder builder, Random random, double wrong);
		}

		private sealed class ObjectNode : SchemaNode
		{
			public readonly List<(string key, bool optional, SchemaNode value)> Properties = new();
			public bool Flexible;

			public override string ToText()
			{
				var properties = Properties.Select(p => (p.optional ? "#optional " : "") + $"\"{p.key}\": {p.value.ToText()}");
				return (Flexible ? "#flexible " : "") + "{ " + string.Join(", ", properties) + " }";
			}

			public override void AppendDocument(StringBuilder builder, Random random, double wrong)
			{
				if (random.NextDouble() < wrong)
				{
					AppendWrongValue(builder, random);
					return;
				}

				var members = new List<Action>();

				foreach (var (key, optional, value) in Properties)
				{
					// Optional ones half the time; a required one dropped only when writing something wrong
					if ((optional && random.Next(2) == 0) || random.NextDouble() < wrong / 2)
						continue;

					members.Add(() =>
					{
						builder.Append('"').Append(key).Append("\":");
						AppendWhitespace(builder, random);
						value.AppendDocument(builder, random, wrong);
					});

					// Now and then the same key twice
					if (random.NextDouble() < wrong / 4)
						members.Add(() => builder.Append('"').Append(key).Append("\": null"));
				}

				// Extra keys: allowed under #flexible, an error otherwise
				if (Flexible ? random.Next(3) == 0 : random.NextDouble() < wrong / 2)
				{
					members.Add(() =>
					{
						builder.Append(random.Next(2) == 0 ? "\"extra\": " : "\"es\\\"caped key\": ");
						AppendFreeValue(builder, random, 2);
					});
				}

				Shuffle(members, random);
				builder.Append('{');

				for (var i = 0; i < members.Count; i++)
				{
					if (i > 0)
						builder.Append(',');

					AppendWhitespace(builder, random);
					members[i]();
					AppendWhitespace(builder, random);
				}

				builder.Append('}');
			}
		}

		private sealed class ArrayNode : SchemaNode
		{
			public SchemaNode Element;

			public override string ToText() => "[ " + Element.ToText() + " ]";

			public override void AppendDocument(StringBuilder builder, Random random, double wrong)
			{
				if (random.NextDouble() < wrong)
				{
					AppendWrongValue(builder, random);
					return;
				}

				builder.Append('[');

				for (var i = random.Next(0, 4); i > 0; i--)
				{
					Element.AppendDocument(builder, random, wrong);

					if (i > 1)
						builder.Append(", ");
				}

				builder.Append(']');
			}
		}

		private sealed class LeafNode : SchemaNode
		{
			public string Text;
			public Func<Random, string> Valid;

			public override string ToText() => Text;

			public override void AppendDocument(StringBuilder builder, Random random, double wrong)
			{
				if (random.NextDouble() < wrong)
					AppendWrongValue(builder, random);
				else
					builder.Append(Valid(random));
			}
		}

		private static readonly string[] Keys = { "a", "b", "key", "_x", "Name2", "id", "value", "z9" };

		private static SchemaNode RandomSchema(Random random, int depth)
		{
			var kind = depth >= 4 ? 2 + random.Next(7) : random.Next(9);

			switch (kind)
			{
				case 0:
				{
					var node = new ObjectNode { Flexible = random.Next(4) == 0 };

					foreach (var key in Keys.OrderBy(_ => random.Next()).Take(random.Next(0, 5)))
						node.Properties.Add((key, random.Next(3) == 0, RandomSchema(random, depth + 1)));

					return node;
				}
				case 1:
					return new ArrayNode { Element = RandomSchema(random, depth + 1) };
				case 2:
					return new LeafNode { Text = "#string", Valid = r => RandomString(r, 1) };
				case 3:
					return new LeafNode { Text = "#string(empty: true)", Valid = r => RandomString(r, 0) };
				case 4:
					return new LeafNode { Text = "#number", Valid = r => r.Next(-1000, 1000).ToString(CultureInfo.InvariantCulture) };
				case 5:
					return new LeafNode
					{
						Text = "#number(min: -50, max: 50)",
						Valid = r => r.Next(-60, 60).ToString(CultureInfo.InvariantCulture)
					};
				case 6:
					return new LeafNode
					{
						Text = "#decimal(min: -1.5e+3, max: 1.0e+3)",
						Valid = r => ((r.NextDouble() - 0.5) * 2400).ToString("R", CultureInfo.InvariantCulture)
					};
				case 7:
					return new LeafNode { Text = "#bool", Valid = r => r.Next(2) == 0 ? "true" : "false" };
				default:
					return new LeafNode { Text = "#null", Valid = _ => "null" };
			}
		}

		private static string RandomString(Random random, int minPieces)
		{
			string[] pieces = { "a", "text", "Ж", "日本", "😀", " ", "\\\"", "\\\\", "\\n", "\\u00e9" };
			var builder = new StringBuilder("\"");

			for (var count = random.Next(minPieces, 5); count > 0; count--)
				builder.Append(pieces[random.Next(pieces.Length)]);

			return builder.Append('"').ToString();
		}

		private static void AppendWrongValue(StringBuilder builder, Random random)
		{
			// The last ones break RFC 8259 inside a string (step 4g)
			string[] values =
			{
				"\"x\"", "\"\"", "12", "-3.5", "1e3", "true", "null", "{}", "[]", "{\"a\": 1}", "[1, 2]", "\"a\tb\"",
				"\"\\uD83D\"", "\"\uD83Dx\""
			};
			builder.Append(values[random.Next(values.Length)]);
		}

		// A value under no schema (skip mode): any structure
		private static void AppendFreeValue(StringBuilder builder, Random random, int depth)
		{
			switch (depth <= 0 ? 2 + random.Next(3) : random.Next(5))
			{
				case 0:
					builder.Append("{\"k\": ");
					AppendFreeValue(builder, random, depth - 1);
					builder.Append(", \"es\\\\c\": [] }");
					break;
				case 1:
					builder.Append('[');
					AppendFreeValue(builder, random, depth - 1);
					builder.Append(", ");
					AppendFreeValue(builder, random, depth - 1);
					builder.Append(']');
					break;
				case 2:
					builder.Append(RandomString(random, 0));
					break;
				case 3:
					builder.Append(random.Next(2) == 0 ? "-0.25e+2" : "7");
					break;
				default:
					builder.Append(random.Next(3) switch { 0 => "true", 1 => "false", _ => "null" });
					break;
			}
		}

		private static void AppendWhitespace(StringBuilder builder, Random random)
		{
			string[] whitespace = { "", "", " ", "\n  ", "\t" };
			builder.Append(whitespace[random.Next(whitespace.Length)]);
		}

		private static void Shuffle<T>(IList<T> list, Random random)
		{
			for (var i = list.Count - 1; i > 0; i--)
			{
				var j = random.Next(i + 1);
				(list[i], list[j]) = (list[j], list[i]);
			}
		}

		/// <summary>A replaced, deleted or inserted unit, or a cut.</summary>
		private static string Mutate(string json, Random random)
		{
			if (json.Length == 0 || random.Next(3) == 0)
				return json;

			var position = random.Next(json.Length);

			switch (random.Next(4))
			{
				case 0:
					return json.Substring(0, position) + Mutations[random.Next(Mutations.Length)] + json.Substring(position + 1);
				case 1:
					return json.Remove(position, 1);
				case 2:
					return json.Insert(position, Mutations[random.Next(Mutations.Length)].ToString());
				default:
					return json.Substring(0, position);
			}
		}

		#endregion
	}
}
