using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Saesentsessis.Json.Schema.Validation.Core.Structure;
using Saesentsessis.Json.Schema.Validation.Core.Validators;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// Holds the two-stage structural validator (<see cref="TwoStageStructuralValidator{TUnits,TSource}"/>, step 4d) to
	/// the step 3 one (<see cref="StructuralValidator{TUnits}"/>): same error code, position, metadata and token length
	/// on every input, in both encodings, under Burst and as managed code.
	/// </summary>
	/// <remarks>
	/// Burst in the Editor runs the AVX2 classifier; managed code runs the scalar one (and UTF-16's per-unit one), so
	/// stage 2 is checked against both. The reference always runs as managed code.
	/// </remarks>
	public unsafe class TwoStageVsGenericTests
	{
		private const int MaxDepth = JsonValidationContext.DefaultMaxDepth;

		// Units that break JSON in interesting ways when written over a generated input
		private const string Mutations = "\"\\{}[],:-+.0159eEnutfx \t";

		public enum Variant
		{
			IndexUtf8,
			IndexUtf16
		}

		private static readonly Variant[] AllVariants = (Variant[])Enum.GetValues(typeof(Variant));

		[Test]
		[TestCaseSource(typeof(SchemaValidationTwinTests), nameof(SchemaValidationTwinTests.Cases))]
		public void TwinCases_Match(string schemaText, string json, bool expectedValid)
		{
			AssertAllMatch(json, false, MaxDepth);
		}

		[TestCase("Data/Monkey.json")]
		[TestCase("Data/Int64_array_x1024_full_range.json")]
		[TestCase(null)]
		public void Samples_EveryPrefixAndMutation_Match(string jsonPath)
		{
			// A null path is the Example input
			foreach (var json in DifferentialInputs.PrefixesAndMutations(DifferentialInputs.ReadSample(jsonPath)))
				AssertAllMatch(json, false, MaxDepth);
		}

		[Test]
		public void BlockBoundaries_Match()
		{
			foreach (var (_, json) in DifferentialInputs.BlockBoundaries())
				AssertAllMatch(json, false, MaxDepth);
		}

		[Test]
		public void NonAsciiAndEscapes_Match()
		{
			foreach (var json in DifferentialInputs.NonAsciiAndEscapes)
				AssertAllMatch(json, false, MaxDepth);
		}

		[TestCase("[[[[[[1]]]]]]")]
		[TestCase("{\"a\": {\"b\": {\"c\": [1, {\"d\": null}]}}}")]
		[TestCase("[ [ [ [ [ \"x\" , [ ] ] ] ] ] ]")]
		[TestCase("{\"a\" : { } , \"b\" : [ { \"c\" : [ [ ] ] } ] }")]
		[TestCase("[1, [2, [3, [4, [5, [6]]]]]]")]
		[TestCase("{\"a\":{\"a\":{\"a\":{\"a\":{\"a\":1}}}}}")]
		[TestCase("[[[[[[")]
		[TestCase("{\"a\":{\"a\":{\"a\":")]
		[TestCase("[1,[1,[1,")]
		[TestCase("")]
		[TestCase("  \n ")]
		public void DepthAndEmptyInput_Match(string json)
		{
			for (var maxDepth = 1; maxDepth <= 8; maxDepth++)
			{
				AssertAllMatch(json, false, maxDepth);
				AssertAllMatch(json, true, maxDepth);
			}
		}

		[TestCase(999)]
		[TestCase(1000)]
		[TestCase(1001)]
		public void DeepNesting_UsesTheContextStack(int maxDepth)
		{
			// 1000 levels: the stack is far past one register's worth of frames
			var json = new string('[', 500) + string.Concat(Enumerable.Repeat("{\"a\":", 499)) + "1" +
			           new string('}', 499) + new string(']', 500);

			AssertAllMatch(json, false, maxDepth);
		}

		[Test]
		public void LongInputs_AcrossWindows_Match()
		{
			// Strings longer than a stage 1 window (64 blocks), with escapes and ends near window boundaries
			const int window = JsonStructuralStream<Utf8CodeUnits>.WindowBlocks * 64;

			foreach (var length in new[] { window - 70, window - 3, window, window + 1, window + 63, 3 * window + 5 })
			{
				var text = new string('a', length);

				AssertAllMatch("[\"" + text + "\"]", false, MaxDepth);
				AssertAllMatch("[\"" + text + "\\n\"]", false, MaxDepth);
				AssertAllMatch("[\"" + text + "\\q\"]", false, MaxDepth);
				AssertAllMatch("[\"\\t" + text + "\", 1]", false, MaxDepth);
				AssertAllMatch("[\"" + text, false, MaxDepth);
				AssertAllMatch("{\"" + text + "\": 1, \"k\\\"" + text + "\": [true]}", false, MaxDepth);
			}

			// Many structurals: every window is full of entries
			var numbers = "[" + string.Join(",", Enumerable.Range(0, 5000).Select(i => (i * 7919 % 1000).ToString())) + "]";
			AssertAllMatch(numbers, false, MaxDepth);
			AssertAllMatch(numbers.Substring(0, numbers.Length - 1), false, MaxDepth);
			AssertAllMatch(numbers.Replace(",500,", ",50x,"), false, MaxDepth);

			var brackets = "[" + string.Join(",", Enumerable.Repeat("[[],{}]", 3000)) + "]";
			AssertAllMatch(brackets, false, MaxDepth);
		}

		[Test]
		public void Utf8Violations_AtEveryOffset_Match()
		{
			// Valid and broken sequences, control characters, at every offset across two blocks, in a value, a key and
			// an unterminated string (step 4g)
			byte[][] sequences =
			{
				new byte[] { 0x80 }, new byte[] { 0xC3 }, new byte[] { 0xC3, 0xA9 }, new byte[] { 0xE2, 0x82, 0xAC },
				new byte[] { 0xE2, 0x82 }, new byte[] { 0xED, 0xA0, 0x80 }, new byte[] { 0xF0, 0x9F, 0x98, 0x80 },
				new byte[] { 0xF4, 0x90, 0x80, 0x80 }, new byte[] { 0xC0, 0xAF }, new byte[] { 0xFF },
				new byte[] { 0x01 }, new byte[] { 0x1F }, new byte[] { 0x09 }, new byte[] { 0x5C, 0x01 }
			};
			(string open, string close)[] contexts = { ("[\"", "\"]"), ("{\"", "\": 1}"), ("[\"", "") };

			for (var pad = 0; pad < 140; pad++)
			foreach (var sequence in sequences)
			foreach (var (open, close) in contexts)
			{
				var bytes = Encoding.ASCII.GetBytes(open + new string('a', pad))
					.Concat(sequence).Concat(Encoding.ASCII.GetBytes(close)).ToArray();

				AssertAllMatch(bytes, null, false, MaxDepth, null);
			}
		}

		[Test]
		public void Utf16Violations_AtEveryOffset_Match()
		{
			string[] pieces =
			{
				"\uD83D", "\uDE00", "😀", "\uD83D\uD83D", "\u0001", "\t", "é中", "\\uD83D",
				"\\uDE00", "\\uD83D\\uDE00", "\\uD83D\\n",
				// Escapes stage 1 validates itself (step 4g), their hex digits crossing the block boundary at some pad
				"\\u00e9", "\\u00E9x", "\\u12G4", "\\u123", "\\uG", "\\q", "\\x", "\\uDFFF", "\\ud800\\udc00", "\\uD800\\uDBFF",
				"\\uDBFF\\uE000", "\\u0041\\u", "\\\\\\u0041", "\\\\u0041", "\\\"\\/\\b\\f\\n\\r\\t", "\\u", "\\uD",
				"\\uDa00", "\\ucafe", "\\uC0DE\\uD0D0"
			};

			for (var pad = 0; pad < 140; pad++)
			foreach (var piece in pieces)
			{
				var text = new string('a', pad) + piece;

				AssertAllMatch("[\"" + text + "\"]", false, MaxDepth);
				AssertAllMatch("{\"" + text + "\": 1}", false, MaxDepth);
				AssertAllMatch("[\"" + text, false, MaxDepth);
			}
		}

		[Test]
		public void ConformanceCorpus_Match()
		{
			var folder = ConformanceTests.FindCorpus();

			if (folder == null)
				Assert.Ignore("JSONTestSuite corpus not found.");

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

				AssertAllMatch(bytes, text, false, MaxDepth, Path.GetFileName(path));

				// And the last 64 prefixes of each
				for (var length = Math.Max(0, bytes.Length - 64); length < bytes.Length; length++)
					AssertAllMatch(bytes.AsSpan(0, length).ToArray(), null, false, MaxDepth, Path.GetFileName(path));
			}
		}

		[TestCase(SimdjsonDataTests.CheckerFolder)]
		[TestCase(SimdjsonDataTests.ExamplesFolder)]
		public void SimdjsonData_Match(string corpus)
		{
			var folder = ConformanceTests.FindCorpus(corpus);

			if (folder == null)
				Assert.Ignore($"{corpus} not found.");

			foreach (var path in Directory.GetFiles(folder, "*.*json", SearchOption.AllDirectories))
			{
				var bytes = File.ReadAllBytes(path);
				AssertAllMatch(bytes, SimdjsonDataTests.DecodeOrNull(bytes), false, MaxDepth, Path.GetFileName(path));
			}
		}

		[Test]
		public void RandomDocuments_Match()
		{
			var random = new Random(4321);
			int[] depths = { 1, 2, 3, 5, MaxDepth };

			for (var i = 0; i < 4000; i++)
			{
				// One in ten is long enough to cross several stage 1 windows
				var budget = random.Next(10) == 0 ? 3000 : random.Next(1, 40);
				var json = Mutate(RandomDocument(random, budget), random);
				var canBeEmpty = random.Next(2) == 0;
				var maxDepth = depths[random.Next(depths.Length)];

				AssertAllMatch(json, canBeEmpty, maxDepth);

				// And a UTF-8 byte broken in place (step 4g)
				var bytes = Encoding.UTF8.GetBytes(json);

				if (bytes.Length > 0)
				{
					byte[] broken = { 0x80, 0xBF, 0xC0, 0xC3, 0xE2, 0xED, 0xF0, 0xF4, 0xF8, 0xFF, 0x00, 0x1F };
					bytes[random.Next(bytes.Length)] = broken[random.Next(broken.Length)];
					AssertAllMatch(bytes, null, canBeEmpty, maxDepth, null);
				}
			}
		}

		#region Checking

		private static void AssertAllMatch(string json, bool canBeEmpty, int maxDepth)
		{
			AssertAllMatch(Encoding.UTF8.GetBytes(json), json, canBeEmpty, maxDepth, null);
		}

		/// <param name="utf16">The same text for the UTF-16 variants, or null to run UTF-8 only.</param>
		private static void AssertAllMatch(byte[] utf8, string utf16, bool canBeEmpty, int maxDepth, string label)
		{
			var stack = new byte[maxDepth];
			var expectedUtf8 = ReferenceUtf8(utf8, canBeEmpty, maxDepth);
			var expectedUtf16 = utf16 != null ? ReferenceUtf16(utf16, canBeEmpty, maxDepth) : default;

			fixed (byte* utf8Data = utf8)
			fixed (char* utf16Data = utf16)
			fixed (byte* stackData = stack)
			{
				foreach (var variant in AllVariants)
				{
					var isUtf16 = variant == Variant.IndexUtf16;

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
							Variant = variant,
							CanBeEmpty = canBeEmpty,
							MaxDepth = maxDepth,
							Stack = stackData,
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

						AssertSame(isUtf16 ? expectedUtf16 : expectedUtf8, actual,
							$"{variant} {(burst ? "Burst" : "managed")}, maxDepth {maxDepth}, canBeEmpty {canBeEmpty}",
							label ?? Describe(utf8));
					}
				}
			}
		}

		private static void AssertSame(in JsonOperationResult expected, in JsonOperationResult actual, string what,
			string input)
		{
			if (expected.ErrorCode == actual.ErrorCode && expected.CharacterIndex == actual.CharacterIndex &&
			    expected.ErrorMetadata == actual.ErrorMetadata && expected.TokenLength == actual.TokenLength)
				return;

			Assert.Fail($"{what}: step 3 {expected.ErrorCode} at {expected.CharacterIndex} " +
			            $"(meta {expected.ErrorMetadata}, token {expected.TokenLength}), two-stage {actual.ErrorCode} at " +
			            $"{actual.CharacterIndex} (meta {actual.ErrorMetadata}, token {actual.TokenLength}). Input: {input}");
		}

		private static string Describe(byte[] input)
		{
			var text = Encoding.UTF8.GetString(input);
			return text.Length <= 300 ? text : text.Substring(0, 300) + $"… ({input.Length} bytes)";
		}

		private static JsonOperationResult ReferenceUtf8(byte[] data, bool canBeEmpty, int maxDepth)
		{
			var result = JsonOperationResult.Succeeded;

			fixed (byte* ptr = data)
				new StructuralValidator<Utf8CodeUnits>(ptr, data.Length, canBeEmpty, maxDepth, &result).Run();

			return result;
		}

		private static JsonOperationResult ReferenceUtf16(string data, bool canBeEmpty, int maxDepth)
		{
			var result = JsonOperationResult.Succeeded;

			fixed (char* ptr = data)
				new StructuralValidator<Utf16CodeUnits>((byte*)ptr, data.Length, canBeEmpty, maxDepth, &result).Run();

			return result;
		}

		[BurstCompile(CompileSynchronously = true, DisableSafetyChecks = true)]
		internal struct ValidateJob : IJob
		{
			[NativeDisableUnsafePtrRestriction] public byte* Data;
			public int Length;
			public Variant Variant;
			public bool CanBeEmpty;
			public int MaxDepth;
			[NativeDisableUnsafePtrRestriction] public byte* Stack;
			[NativeDisableUnsafePtrRestriction] public JsonOperationResult* Result;
			[NativeDisableUnsafePtrRestriction] public int* RanManaged;

			public void Execute()
			{
				MarkManaged();
				*Result = JsonOperationResult.Succeeded;

				switch (Variant)
				{
					case Variant.IndexUtf8:
						new TwoStageStructuralValidator<Utf8CodeUnits, JsonStructuralIndexSource<Utf8CodeUnits>>(Data,
							Length, CanBeEmpty, MaxDepth, Stack, Result).Run();
						break;
					case Variant.IndexUtf16:
						new TwoStageStructuralValidator<Utf16CodeUnits, JsonStructuralIndexSource<Utf16CodeUnits>>(Data,
							Length, CanBeEmpty, MaxDepth, Stack, Result).Run();
						break;
				}
			}

			[BurstDiscard]
			private void MarkManaged() => *RanManaged = 1;
		}

		#endregion

		#region Random documents

		/// <summary>A random valid document of about <paramref name="budget"/> values, with random whitespace.</summary>
		private static string RandomDocument(Random random, int budget)
		{
			var builder = new StringBuilder();

			if (random.Next(2) == 0)
				AppendObject(builder, random, 1, ref budget);
			else
				AppendArray(builder, random, 1, ref budget);

			return builder.ToString();
		}

		private static void AppendValue(StringBuilder builder, Random random, int depth, ref int budget)
		{
			budget--;
			var kind = depth >= 10 || budget <= 0 ? 2 + random.Next(4) : random.Next(6);

			switch (kind)
			{
				case 0:
					AppendObject(builder, random, depth + 1, ref budget);
					break;
				case 1:
					AppendArray(builder, random, depth + 1, ref budget);
					break;
				case 2:
					AppendString(builder, random);
					break;
				case 3:
				case 4:
					string[] numbers = { "0", "-0", "7", "123", "-45", "3.25", "-0.5e+3", "1E9", "6.02e-23", "99999999999999999999" };
					builder.Append(numbers[random.Next(numbers.Length)]);
					break;
				default:
					string[] literals = { "true", "false", "null" };
					builder.Append(literals[random.Next(literals.Length)]);
					break;
			}
		}

		private static void AppendObject(StringBuilder builder, Random random, int depth, ref int budget)
		{
			builder.Append('{');
			AppendWhitespace(builder, random);

			var count = budget > 0 ? random.Next(0, Math.Min(8, budget + 1)) : 0;

			for (var i = 0; i < count; i++)
			{
				if (i > 0)
				{
					builder.Append(',');
					AppendWhitespace(builder, random);
				}

				AppendString(builder, random);
				AppendWhitespace(builder, random);
				builder.Append(':');
				AppendWhitespace(builder, random);
				AppendValue(builder, random, depth, ref budget);
				AppendWhitespace(builder, random);
			}

			builder.Append('}');
		}

		private static void AppendArray(StringBuilder builder, Random random, int depth, ref int budget)
		{
			builder.Append('[');
			AppendWhitespace(builder, random);

			var count = budget > 0 ? random.Next(0, Math.Min(8, budget + 1)) : 0;

			for (var i = 0; i < count; i++)
			{
				if (i > 0)
				{
					builder.Append(',');
					AppendWhitespace(builder, random);
				}

				AppendValue(builder, random, depth, ref budget);
				AppendWhitespace(builder, random);
			}

			builder.Append(']');
		}

		private static void AppendString(StringBuilder builder, Random random)
		{
			// Mostly valid; a few raw control characters, lone surrogates and lone surrogate escapes (step 4g)
			string[] pieces =
			{
				"a", "key", "Ж", "日本", "😀", " ", "\\\"", "\\\\", "\\n", "\\/", "\\u00e9", "\\uD83D\\uDE00", "a", "key",
				"Ж", " ", "\t", "\u0001", "\uD83D", "\\uDE00", "\\uD83Dx"
			};

			builder.Append('"');

			for (var count = random.Next(0, 6); count > 0; count--)
				builder.Append(pieces[random.Next(pieces.Length)]);

			builder.Append('"');
		}

		private static void AppendWhitespace(StringBuilder builder, Random random)
		{
			string[] whitespace = { "", "", "", " ", "\n  ", "\t", "\r\n" };
			builder.Append(whitespace[random.Next(whitespace.Length)]);
		}

		/// <summary>Half the documents stay valid; the rest get a replaced, deleted or inserted unit, or are cut.</summary>
		private static string Mutate(string json, Random random)
		{
			if (json.Length == 0 || random.Next(2) == 0)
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
