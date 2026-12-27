using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Saesentsessis.Json.Schema.Validation.Core.Duplicates;
using Saesentsessis.Json.Schema.Validation.Core.Structure;
using Saesentsessis.Json.Schema.Validation.Core.Validators;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Debug = UnityEngine.Debug;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// Throughput of the validator cores on inputs of about 8 MB (and one small document), single-pass against two-stage.
	/// Runs only with the environment variable <c>UVJSON_BENCHMARK=1</c>; use <c>--burst-force-sync-compilation</c> so
	/// every timed run is Burst code. <c>UVJSON_BENCHMARK_OUT=&lt;file&gt;</c> also writes the table to a file, and
	/// <c>UVJSON_BENCHMARK_VARIANTS=&lt;name&gt;,…</c> times only those variants.
	/// </summary>
	/// <remarks>
	/// Times a Burst job that loops one core over the input, so it measures the cores, not the per-call overhead of
	/// <see cref="JsonValidator"/>. GB/s is input bytes per second (UTF-16 input is twice the bytes of UTF-8).
	/// </remarks>
	[Category("Benchmark")]
	public class ValidatorBenchmarks
	{
		private const int TargetBytes = 8 << 20;
		private const long BytesPerRun = 256L << 20;
		private const int Repetitions = 7;

		private static readonly List<string> Report = new();

		public enum Variant
		{
			GenericSchemaUtf8,
			GenericSchemaUtf16,
			GenericStructuralUtf8,
			GenericStructuralUtf16,

			// Stage 1 alone (step 4c): classify and scan every block; the second also flattens the structural
			// positions into an index that is reset every window, as stage 2 will consume it
			Stage1Utf8,
			Stage1IndexUtf8,

			// Stage 1 as the validators run it (step 4g): JsonStructuralStream.Refill, Unicode check included
			Stage1RefillUtf8,

			// Two-stage structural validation (step 4d)
			TwoStageIndexUtf8,

			// UTF-16 stage 1 narrowed to bytes (step 4e), with the window
			TwoStageIndexUtf16,

			// Two-stage schema validation (step 4f)
			TwoStageSchemaUtf8,
			TwoStageSchemaUtf16,
		}

		// Entries in the stage 1 index window: 8 KB of input at worst one entry per byte (32 KB of uint)
		private const int IndexWindow = 8192;

		[OneTimeSetUp]
		public void RequireOptIn()
		{
			if (Environment.GetEnvironmentVariable("UVJSON_BENCHMARK") != "1")
				Assert.Ignore("Benchmarks run only with UVJSON_BENCHMARK=1.");

			Report.Clear();
			Report.Add("| Input | Variant | MB | Best GB/s | Median GB/s | Best ns/doc |");
			Report.Add("|---|---|---:|---:|---:|---:|");
		}

		[OneTimeTearDown]
		public void WriteReport()
		{
			if (Report.Count <= 2)
				return;

			var table = string.Join("\n", Report);
			Debug.Log("[uvjson benchmark]\n" + table);

			var path = Environment.GetEnvironmentVariable("UVJSON_BENCHMARK_OUT");

			if (string.IsNullOrEmpty(path) == false)
				File.WriteAllText(path, table + "\n");
		}

		[TestCase("monkey")]
		[TestCase("int64")]
		[TestCase("int64limits")]
		[TestCase("uint64")]
		[TestCase("strings")]
		[TestCase("stringlimits")]
		[TestCase("shortlimits")]
		[TestCase("pretty")]
		[TestCase("nested")]
		[TestCase("shortstrings")]
		[TestCase("decimals")]
		[TestCase("decimallimits")]
		[TestCase("nonascii")]
		[TestCase("small")]
		[TestCase("twitter")]
		[TestCase("citm_catalog")]
		[TestCase("canada")]
		public unsafe void Throughput(string input)
		{
			// UVJSON_BENCHMARK_INPUTS=<name>,<name>: time only those inputs
			var inputs = Environment.GetEnvironmentVariable("UVJSON_BENCHMARK_INPUTS");

			if (string.IsNullOrEmpty(inputs) == false && inputs.Split(',').Contains(input, StringComparer.Ordinal) == false)
				Assert.Ignore($"{input} not in UVJSON_BENCHMARK_INPUTS.");

			var (schemaText, json) = BuildInput(input);
			using var schema = TestUtils.CompileSchema(schemaText);

			var utf8 = Encoding.UTF8.GetBytes(json);
			DumpInput(input, utf8);

			using var utf8Data = new NativeArray<byte>(utf8, Allocator.Persistent);
			using var utf16Data = new NativeArray<ushort>(json.Length, Allocator.Persistent,
				NativeArrayOptions.UninitializedMemory);

			fixed (char* chars = json)
				UnsafeUtility.MemCpy(utf16Data.GetUnsafePtr(), chars, json.Length * 2L);

			var only = Environment.GetEnvironmentVariable("UVJSON_BENCHMARK_VARIANTS");

			foreach (Variant variant in Enum.GetValues(typeof(Variant)))
			{
				// UVJSON_BENCHMARK_VARIANTS=<name>,<name>: time only those
				if (string.IsNullOrEmpty(only) == false &&
				    only.Split(',').Contains(variant.ToString(), StringComparer.Ordinal) == false)
					continue;

				var isUtf16 = variant.ToString().EndsWith("Utf16", StringComparison.Ordinal);
				var bytes = isUtf16 ? utf16Data.Length * 2L : utf8Data.Length;

				var (best, median) = Measure(variant, schema.AsView(), isUtf16, utf8Data, utf16Data, bytes);
				var nanosecondsPerDocument = bytes / best;

				Report.Add(FormattableString.Invariant($"| {input} | {variant} | {bytes / 1048576.0:F1} | {best:F2} | ") +
				           FormattableString.Invariant($"{median:F2} | {nanosecondsPerDocument:F0} |"));
				TestContext.WriteLine($"{input} {variant}: best {best:F2} GB/s, median {median:F2} GB/s");
			}
		}

		/// <summary>
		/// The small-input crossover (step 4i): step 3 against two-stage, per document, on documents of 24 bytes to
		/// 3 KB in three shapes, for the threshold below which <see cref="JsonValidator"/> keeps the step 3 validators.
		/// </summary>
		[Test]
		public unsafe void Crossover()
		{
			Variant[] pairs =
			{
				Variant.GenericStructuralUtf8, Variant.TwoStageIndexUtf8, Variant.GenericStructuralUtf16,
				Variant.TwoStageIndexUtf16, Variant.GenericSchemaUtf8, Variant.TwoStageSchemaUtf8,
				Variant.GenericSchemaUtf16, Variant.TwoStageSchemaUtf16
			};

			(string name, string schema, string element)[] shapes =
			{
				("records", "[ { \"id\": #number(min: 0), \"name\": #string, \"tags\": [ #string ], \"ok\": #bool } ]",
					"{\"id\": 12, \"name\": \"Good Beach\", \"tags\": [\"ex\", \"ad\"], \"ok\": true}"),
				("text", "[ #string ]", "\"Привіт, світ ✓ 日本 ok\""),
				("numbers", "[ #number ]", "-3456789")
			};

			foreach (var (name, schemaText, element) in shapes)
			{
				using var schema = TestUtils.CompileSchema(schemaText);

				foreach (var target in new[] { 24, 48, 96, 192, 384, 768, 1536, 3072 })
				{
					var builder = new StringBuilder("[").Append(element);

					while (Encoding.UTF8.GetByteCount(builder.ToString()) + element.Length + 2 <= target)
						builder.Append(", ").Append(element);

					var json = builder.Append(']').ToString();
					var utf8 = Encoding.UTF8.GetBytes(json);

					using var utf8Data = new NativeArray<byte>(utf8, Allocator.Persistent);
					using var utf16Data = new NativeArray<ushort>(json.Length, Allocator.Persistent,
						NativeArrayOptions.UninitializedMemory);

					fixed (char* chars = json)
						UnsafeUtility.MemCpy(utf16Data.GetUnsafePtr(), chars, json.Length * 2L);

					foreach (var variant in pairs)
					{
						var isUtf16 = variant.ToString().EndsWith("Utf16", StringComparison.Ordinal);
						var bytes = isUtf16 ? utf16Data.Length * 2L : utf8Data.Length;
						var (best, _) = Measure(variant, schema.AsView(), isUtf16, utf8Data, utf16Data, bytes, 32L << 20);

						Report.Add(FormattableString.Invariant(
							$"| {name}-{utf8.Length} | {variant} | {bytes / 1024.0:F2} KB | {best:F2} | | {bytes / best:F0} |"));
					}
				}
			}
		}

		/// <summary>
		/// Whether throughput depends on where the input sits within a 4 KB page (step 4i): the int64 input copied to 16
		/// offsets, structural UTF-8 step 3 and two-stage on each. A spread on two-stage only points at 4K aliasing
		/// between the input loads and the stage 1 window's stores.
		/// </summary>
		[Test]
		public unsafe void PageOffsets()
		{
			var (schemaText, json) = BuildInput("int64");
			using var schema = TestUtils.CompileSchema(schemaText);
			var utf8 = Encoding.UTF8.GetBytes(json);

			using var buffer = new NativeArray<byte>(utf8.Length + 8192 + 64, Allocator.Persistent);
			using var unused = new NativeArray<ushort>(1, Allocator.Persistent);
			var basePointer = (byte*)buffer.GetUnsafePtr();

			// The page-aligned start inside the buffer
			var aligned = (byte*)(((long)basePointer + 4095) & ~4095L);

			for (var offset = 0; offset < 4096; offset += 256)
			{
				fixed (byte* source = utf8)
					UnsafeUtility.MemCpy(aligned + offset, source, utf8.Length);

				var view = NativeArrayUnsafeUtility.ConvertExistingDataToNativeArray<byte>(aligned + offset, utf8.Length,
					Allocator.None);
#if ENABLE_UNITY_COLLECTIONS_CHECKS
				NativeArrayUnsafeUtility.SetAtomicSafetyHandle(ref view, AtomicSafetyHandle.GetTempMemoryHandle());
#endif

				foreach (var variant in new[] { Variant.GenericStructuralUtf8, Variant.TwoStageIndexUtf8 })
				{
					var (best, median) = Measure(variant, schema.AsView(), false, view, unused, utf8.Length, 64L << 20);

					Report.Add(FormattableString.Invariant(
						$"| int64+{offset} | {variant} | {utf8.Length / 1048576.0:F1} | {best:F2} | {median:F2} | |"));
				}
			}
		}

		private static unsafe (double best, double median) Measure(Variant variant, JsonSchemaView schema,
			bool isUtf16, NativeArray<byte> utf8, NativeArray<ushort> utf16, long bytes, long bytesPerRun = BytesPerRun)
		{
			var result = JsonOperationResult.Succeeded;
			var ranManaged = 0;
			var sink = 0L;
			using var indices = new NativeArray<uint>(IndexWindow + 64 + JsonStructuralIndexer.Slack, Allocator.Persistent);
			using var seenSet = new JsonValidationContext(1, Allocator.Persistent);
			using var stack = new NativeArray<byte>(JsonValidationContext.DefaultMaxDepth * JsonValidationContext.FrameBytes,
				Allocator.Persistent);

			var job = new BenchmarkJob
			{
				Data = isUtf16 ? (byte*)utf16.GetUnsafeReadOnlyPtr() : (byte*)utf8.GetUnsafeReadOnlyPtr(),
				Length = isUtf16 ? utf16.Length : utf8.Length,
				Nodes = schema.Nodes,
				NodeCount = schema.NodeCount,
				Properties = schema.Properties,
				PropertyCount = schema.PropertyCount,
				Keys = schema.Keys,
				KeyByteCount = schema.KeyByteCount,
				Variant = variant,
				Iterations = 1,
				Result = &result,
				RanManaged = &ranManaged,
				Indices = (uint*)indices.GetUnsafePtr(),
				Stack = (byte*)stack.GetUnsafePtr(),
				SeenSet = seenSet.SeenSet,
				Sink = &sink
			};

			// Warm-up (and Burst compilation, which --burst-force-sync-compilation makes synchronous)
			job.Run();
			Assert.AreEqual(JsonOperationError.None, result.ErrorCode, $"{variant} rejects the benchmark input.");

			ranManaged = 0;
			job.Iterations = (int)Math.Max(1, bytesPerRun / bytes);

			var seconds = new double[Repetitions];

			for (var repetition = 0; repetition < Repetitions; repetition++)
			{
				var start = Stopwatch.GetTimestamp();
				job.Run();
				seconds[repetition] = (Stopwatch.GetTimestamp() - start) / (double)Stopwatch.Frequency;
			}

			Assert.AreEqual(0, ranManaged, $"{variant} ran as managed code: is Burst enabled and compiled?");
			Assert.AreEqual(JsonOperationError.None, result.ErrorCode);

			Array.Sort(seconds);
			var gigabytes = bytes * (double)job.Iterations / 1e9;

			return (gigabytes / seconds[0], gigabytes / seconds[Repetitions / 2]);
		}

		[BurstCompile(DisableSafetyChecks = true)]
		internal unsafe struct BenchmarkJob : IJob
		{
			[NativeDisableUnsafePtrRestriction] public byte* Data;
			public int Length;
			[NativeDisableUnsafePtrRestriction] public RuntimeJsonSchemaNode* Nodes;
			public int NodeCount;
			[NativeDisableUnsafePtrRestriction] public RuntimeJsonSchemaProperty* Properties;
			public int PropertyCount;
			[NativeDisableUnsafePtrRestriction] public byte* Keys;
			public int KeyByteCount;
			public Variant Variant;
			public int Iterations;
			[NativeDisableUnsafePtrRestriction] public JsonOperationResult* Result;
			[NativeDisableUnsafePtrRestriction] public int* RanManaged;
			[NativeDisableUnsafePtrRestriction] public uint* Indices;
			[NativeDisableUnsafePtrRestriction] public byte* Stack;
			[NativeDisableUnsafePtrRestriction] public JsonSeenSet* SeenSet;

			// Stage 1 results are summed here so the work can't be optimised away
			[NativeDisableUnsafePtrRestriction] public long* Sink;

			public void Execute()
			{
				MarkManaged();

				var schema = NativeJsonSchema.ViewOf(Nodes, NodeCount, Properties, PropertyCount, Keys, KeyByteCount);
				const int maxDepth = JsonValidationContext.DefaultMaxDepth;

				for (var i = 0; i < Iterations; i++)
				{
					*Result = JsonOperationResult.Succeeded;

					switch (Variant)
					{
						case Variant.GenericSchemaUtf8:
							new SchemaValidator<Utf8CodeUnits>(Data, Length, schema, JsonValidationOptions.None, maxDepth, null, 0,
								SeenSet, Result).Run();
							break;
						case Variant.GenericSchemaUtf16:
							new SchemaValidator<Utf16CodeUnits>(Data, Length, schema, JsonValidationOptions.None, maxDepth, null, 0,
								SeenSet, Result).Run();
							break;
						case Variant.GenericStructuralUtf8:
							new StructuralValidator<Utf8CodeUnits>(Data, Length, false, maxDepth, Result).Run();
							break;
						case Variant.GenericStructuralUtf16:
							new StructuralValidator<Utf16CodeUnits>(Data, Length, false, maxDepth, Result).Run();
							break;
						case Variant.Stage1Utf8:
							*Sink += Stage1(Data, Length, null);
							break;
						case Variant.Stage1IndexUtf8:
							*Sink += Stage1(Data, Length, Indices);
							break;
						case Variant.Stage1RefillUtf8:
							*Sink += Stage1Refill(Data, Length, Indices);
							break;
						case Variant.TwoStageIndexUtf8:
							new TwoStageStructuralValidator<Utf8CodeUnits, JsonStructuralIndexSource<Utf8CodeUnits>>(Data,
								Length, false, maxDepth, Stack, Result).Run();
							break;
						case Variant.TwoStageIndexUtf16:
							new TwoStageStructuralValidator<Utf16CodeUnits, JsonStructuralIndexSource<Utf16CodeUnits>>(Data,
								Length, false, maxDepth, Stack, Result).Run();
							break;
						case Variant.TwoStageSchemaUtf8:
							new TwoStageSchemaValidator<Utf8CodeUnits, JsonStructuralIndexSource<Utf8CodeUnits>>(Data,
								Length, schema, JsonValidationOptions.None, maxDepth, Stack, null, 0, SeenSet, Result).Run();
							break;
						case Variant.TwoStageSchemaUtf16:
							new TwoStageSchemaValidator<Utf16CodeUnits, JsonStructuralIndexSource<Utf16CodeUnits>>(Data,
								Length, schema, JsonValidationOptions.None, maxDepth, Stack, null, 0, SeenSet, Result).Run();
							break;
					}
				}
			}

			// Structural count (and whether the input ends in a string), with or without flattening
			private static long Stage1(byte* data, int length, uint* indices)
			{
				var tail = stackalloc byte[JsonBlockReader<Utf8CodeUnits>.TailBufferBytes];
				var reader = new JsonBlockReader<Utf8CodeUnits>(data, length, tail);
				var scanner = new JsonStructuralScanner();
				var output = indices;
				var count = 0L;

				while (true)
				{
					var position = (uint)reader.Position;

					if (reader.TryNext(out var block, out _) == false)
						break;

					Utf8CharacterClassifier.Classify(block, out var characters);
					scanner.Next(characters, out var masks);

					if (indices == null)
					{
						count += Unity.Mathematics.math.countbits(masks.Structural);
						continue;
					}

					output = JsonStructuralIndexer.Flatten(output, position, masks.Structural);

					if (output - indices >= IndexWindow)
					{
						// The last entry too, so the stores are observable
						count += output - indices + output[-1];
						output = indices;
					}
				}

				if (indices != null)
					count += output - indices;

				return count + (scanner.IsInString ? 1 : 0);
			}

			// Entries the validators' stream produces, window by window
			private static long Stage1Refill(byte* data, int length, uint* window)
			{
				var tail = stackalloc byte[JsonBlockReader<Utf8CodeUnits>.TailBufferBytes];
				var stream = new JsonStructuralStream<Utf8CodeUnits>(data, length, tail);
				var count = 0L;

				while (true)
				{
					var end = stream.Refill(window);

					if (end == window)
						return count;

					count += end - window + end[-1];
				}
			}

			// Removed by Burst: it only runs when the job runs as managed code
			[BurstDiscard]
			private void MarkManaged() => *RanManaged = 1;
		}

		#region Inputs

		internal static (string schema, string json) BuildInput(string name)
		{
			switch (name)
			{
				case "monkey":
					return (ReadSample("Data/Monkey.uvjsonschema"), Repeat(ReadSample("Data/Monkey.json")));
				case "int64":
					return (ReadSample("Data/Int64_array.uvjsonschema"),
						Repeat(ReadSample("Data/Int64_array_x1024_full_range.json")));
				case "int64limits":
					// The same numbers, every one converted and compared
					return ("[ #number(min: -9223372036854775807, max: 9223372036854775806) ]",
						Repeat(ReadSample("Data/Int64_array_x1024_full_range.json")));
				case "uint64":
					// Hashes: 19 or 20 digits, about as often
					return ("[ #number(min: 0, max: 18446744073709551615) ]", BuildUnsigned());
				case "strings":
					return ("[ #string ]", BuildStrings());
				case "stringlimits":
					// Limits that the raw size of these strings never settles, so every one is counted
					return ("[ #string(min: 40, max: 128) ]", BuildStrings(40));
				case "shortlimits":
					// Names: most are too short for the raw size to settle "min: 2"
					return ("[ #string(min: 2, max: 16) ]", BuildNames());
				case "pretty":
					return (ReadSample("Data/Monkey.uvjsonschema"), Pretty(Repeat(ReadSample("Data/Monkey.json"))));
				case "nested":
					return BuildNested();
				case "shortstrings":
					return BuildShortStrings();
				case "decimals":
					return ("[ #decimal ]", BuildDecimals());
				case "decimallimits":
					// Every value converted and compared
					return ("[ #decimal(min: -1e13, max: 1e13) ]", BuildDecimals());
				case "nonascii":
					return ("[ #string ]", BuildNonAscii());
				case "small":
					// One document under 100 bytes, not repeated: per-document overhead (step 4i's threshold)
					return ("{ \"id\": #number(min: 0), \"name\": #string, \"tags\": [ #string ], \"ok\": #bool }",
						"{\"id\": 12, \"name\": \"Good Beach\", \"tags\": [\"ex\", \"ad\"], \"ok\": true}");
				case "twitter":
				case "citm_catalog":
				case "canada":
					// simdjson's own benchmark documents, once each, so its published numbers compare
					var folder = ConformanceTests.FindCorpus(SimdjsonDataTests.ExamplesFolder);

					if (folder == null)
						Assert.Ignore($"{SimdjsonDataTests.ExamplesFolder} not found.");

					return ("#flexible {}", File.ReadAllText(Path.Combine(folder, name + ".json")));
				default:
					throw new ArgumentException(name);
			}
		}

		private static string BuildUnsigned()
		{
			var random = new Random(64);
			var bytes = new byte[8];
			var builder = new StringBuilder("[");

			while (builder.Length < 8 << 20)
			{
				random.NextBytes(bytes);
				builder.Append(BitConverter.ToUInt64(bytes, 0)).Append(',');
			}

			builder[builder.Length - 1] = ']';
			return builder.ToString();
		}

		/// <summary>
		/// Re-indents JSON the way formatters do (a newline and two spaces per level, a space after colons), so about
		/// a third of the input is whitespace.
		/// </summary>
		private static string Pretty(string json)
		{
			var builder = new StringBuilder(json.Length * 2);
			var depth = 0;
			var inString = false;

			for (var i = 0; i < json.Length; i++)
			{
				var c = json[i];

				if (inString)
				{
					builder.Append(c);

					if (c == '\\')
						builder.Append(json[++i]);
					else if (c == '"')
						inString = false;

					continue;
				}

				switch (c)
				{
					case '"':
						inString = true;
						builder.Append(c);
						break;
					case '{':
					case '[':
						builder.Append(c).Append('\n').Append(' ', ++depth * 2);
						break;
					case '}':
					case ']':
						builder.Append('\n').Append(' ', --depth * 2).Append(c);
						break;
					case ',':
						builder.Append(c).Append('\n').Append(' ', depth * 2);
						break;
					case ':':
						builder.Append(": ");
						break;
					default:
						builder.Append(c);
						break;
				}
			}

			return builder.ToString();
		}

		/// <summary>
		/// Arrays nested 60 deep (numbers at depth 62 of the 64 allowed), repeated: mostly brackets.
		/// </summary>
		private static (string schema, string json) BuildNested()
		{
			const int nesting = 60;

			var schema = string.Concat(Enumerable.Repeat("[ ", nesting + 1)) + "#number" +
			             string.Concat(Enumerable.Repeat(" ]", nesting + 1));
			var element = new string('[', nesting) + "1,2" + new string(']', nesting);

			return (schema, Repeat("[" + element + "]"));
		}

		/// <summary>Records of six keys with string values of 0 to 6 letters: mostly quotes, colons and commas.</summary>
		private static (string schema, string json) BuildShortStrings()
		{
			const string keys = "abcdef";
			const string letters = "abcdefghijklmnopqrstuvwxyz";

			var schema = "[ { " + string.Join(", ", keys.Select(key => $"\"{key}\": #string(empty: true)")) + " } ]";
			var random = new Random(1234);
			var builder = new StringBuilder(TargetBytes + 1024);
			builder.Append('[');

			while (builder.Length < TargetBytes)
			{
				if (builder.Length > 1)
					builder.Append(',');

				builder.Append('{');

				for (var k = 0; k < keys.Length; k++)
				{
					if (k > 0)
						builder.Append(',');

					builder.Append('"').Append(keys[k]).Append("\":\"");

					var length = random.Next(0, 7);

					for (var i = 0; i < length; i++)
						builder.Append(letters[random.Next(letters.Length)]);

					builder.Append('"');
				}

				builder.Append('}');
			}

			builder.Append(']');
			return (schema, builder.ToString());
		}

		/// <summary>Doubles over a wide range of magnitudes, in round-trip form (some with exponents). Deterministic.</summary>
		private static string BuildDecimals()
		{
			var random = new Random(1234);
			var builder = new StringBuilder(TargetBytes + 1024);
			builder.Append('[');

			while (builder.Length < TargetBytes)
			{
				if (builder.Length > 1)
					builder.Append(',');

				var value = (random.NextDouble() * 2 - 1) * Math.Pow(10, random.Next(-6, 12));
				builder.Append(value.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
			}

			builder.Append(']');
			return builder.ToString();
		}

		/// <summary>
		/// Strings of 1 to 32 characters, 7 in 8 of them non-ASCII (Cyrillic, CJK, emoji), the rest ASCII letters.
		/// Deterministic.
		/// </summary>
		private static string BuildNonAscii()
		{
			string[] nonAscii = { "Ж", "ї", "щ", "ç", "日", "本", "語", "✓", "😀" };
			const string ascii = "abcdefghijklmnopqrstuvwxyz";

			var random = new Random(1234);
			var builder = new StringBuilder(TargetBytes + 1024);
			builder.Append('[');

			// About 2.7 UTF-8 bytes per character
			while (builder.Length < TargetBytes / 3)
			{
				if (builder.Length > 1)
					builder.Append(',');

				builder.Append('"');

				var length = random.Next(1, 33);

				for (var i = 0; i < length; i++)
				{
					if (random.Next(8) == 0)
						builder.Append(ascii[random.Next(ascii.Length)]);
					else
						builder.Append(nonAscii[random.Next(nonAscii.Length)]);
				}

				builder.Append('"');
			}

			builder.Append(']');
			return builder.ToString();
		}

		/// <summary>
		/// With <c>UVJSON_BENCHMARK_DUMP=&lt;folder&gt;</c>, writes the UTF-8 input to <c>&lt;folder&gt;/&lt;name&gt;.json</c>, so
		/// other libraries (simdjson) can be timed on the same bytes.
		/// </summary>
		private static void DumpInput(string name, byte[] utf8)
		{
			var folder = Environment.GetEnvironmentVariable("UVJSON_BENCHMARK_DUMP");

			if (string.IsNullOrEmpty(folder))
				return;

			Directory.CreateDirectory(folder);
			File.WriteAllBytes(Path.Combine(folder, name + ".json"), utf8);
		}

		private static string ReadSample(string path) => File.ReadAllText(TestUtils.GetSamplePath(path));

		/// <summary>Repeats the elements of a JSON array until it is about <see cref="TargetBytes"/> long.</summary>
		private static string Repeat(string jsonArray)
		{
			var open = jsonArray.IndexOf('[');
			var close = jsonArray.LastIndexOf(']');
			var elements = jsonArray.Substring(open + 1, close - open - 1).Trim();
			var copies = Math.Max(1, TargetBytes / Math.Max(1, Encoding.UTF8.GetByteCount(elements)));

			return "[" + string.Join(",", Enumerable.Repeat(elements, copies)) + "]";
		}

		/// <summary>
		/// Strings of 1 to 64 characters: mostly ASCII, some escapes (1 in 16) and some non-ASCII text (1 in 16).
		/// Deterministic.
		/// </summary>
		private static string BuildNames()
		{
			var random = new Random(1234);
			var builder = new StringBuilder(TargetBytes + 64);
			builder.Append('[');

			while (builder.Length < TargetBytes)
			{
				if (builder.Length > 1)
					builder.Append(',');

				builder.Append('"');

				for (var length = random.Next(2, 13); length > 0; length--)
					builder.Append((char)random.Next('a', 'z' + 1));

				builder.Append('"');
			}

			return builder.Append(']').ToString();
		}

		private static string BuildStrings(int shortest = 1)
		{
			const string ascii = "abcdefghijklmnopqrstuvwxyz ABCDEFGHIJKLMNOPQRSTUVWXYZ 0123456789";
			string[] escapes = { "\\\"", "\\\\", "\\n", "\\t", "\\u00e9", "\\/" };
			string[] nonAscii = { "é", "ü", "Ж", "日本", "✓" };

			var random = new Random(1234);
			var builder = new StringBuilder(TargetBytes + 1024);
			builder.Append('[');

			while (builder.Length < TargetBytes)
			{
				if (builder.Length > 1)
					builder.Append(", ");

				builder.Append('"');

				var length = random.Next(shortest, 65);

				for (var i = 0; i < length; i++)
				{
					var roll = random.Next(16);

					if (roll == 0)
						builder.Append(escapes[random.Next(escapes.Length)]);
					else if (roll == 1)
						builder.Append(nonAscii[random.Next(nonAscii.Length)]);
					else
						builder.Append(ascii[random.Next(ascii.Length)]);
				}

				builder.Append('"');
			}

			builder.Append(']');
			return builder.ToString();
		}

		#endregion
	}
}
