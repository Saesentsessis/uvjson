using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Saesentsessis.Json.Schema.Validation.Core.Structure;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// The flatten alone (<see cref="JsonStructuralIndexer"/>): each benchmark input's structural masks are computed
	/// once, then each path flattens them into a reused window: tzcnt only, and the byte-at-a-time AVX2 or SSE4.1 path
	/// above a threshold. Reports ns per 64-unit block (best of 7) and the average structurals per block.
	/// Runs only with <c>UVJSON_BENCHMARK=1</c>; <c>UVJSON_BENCHMARK_OUT=&lt;file&gt;</c> appends the table.
	/// </summary>
	public class FlattenBenchmarks
	{
		private const int Repetitions = 7;
		private const long BlocksPerRun = 4L << 20;
		private const int WindowEntries = 8192;

		public enum Mode
		{
			Bits,
			Avx2,
			Sse41
		}

		[OneTimeSetUp]
		public void RequireOptIn()
		{
			if (Environment.GetEnvironmentVariable("UVJSON_BENCHMARK") != "1")
				Assert.Ignore("Benchmarks run only with UVJSON_BENCHMARK=1.");
		}

		[Test]
		public unsafe void Paths()
		{
			(Mode mode, int threshold)[] paths =
			{
				(Mode.Bits, 64), (Mode.Avx2, 0), (Mode.Avx2, 8), (Mode.Avx2, 12), (Mode.Avx2, 16), (Mode.Avx2, 24),
				(Mode.Sse41, 0), (Mode.Sse41, 8), (Mode.Sse41, 16), (Mode.Sse41, 24)
			};
			string[] inputs = { "monkey", "int64", "strings", "pretty", "nested", "shortstrings", "decimals", "nonascii" };

			var report = new StringBuilder();
			report.AppendLine("| Input | Structurals/block | Path | Threshold | ns/block |");
			report.AppendLine("|---|---:|---|---:|---:|");

			foreach (var input in inputs)
			{
				var (_, json) = ValidatorBenchmarks.BuildInput(input);
				var utf8 = Encoding.UTF8.GetBytes(json);
				var blocks = (utf8.Length + 63) / 64;

				using var data = new NativeArray<byte>(utf8, Allocator.Persistent);
				using var masks = new NativeArray<ulong>(blocks, Allocator.Persistent);
				using var window = new NativeArray<uint>(WindowEntries + 64 + JsonStructuralIndexer.Slack, Allocator.Persistent);

				var ranManaged = 0;
				var sink = 0L;

				new MaskJob
				{
					Data = (byte*)data.GetUnsafeReadOnlyPtr(),
					Length = data.Length,
					Masks = (ulong*)masks.GetUnsafePtr(),
					RanManaged = &ranManaged
				}.Run();

				var structurals = 0L;
				foreach (var mask in masks)
					structurals += math.countbits(mask);

				foreach (var (mode, threshold) in paths)
				{
					var job = new FlattenJob
					{
						Masks = (ulong*)masks.GetUnsafeReadOnlyPtr(),
						Blocks = blocks,
						Mode = mode,
						Threshold = threshold,
						Iterations = 1,
						Window = (uint*)window.GetUnsafePtr(),
						Sink = &sink,
						RanManaged = &ranManaged
					};

					job.Run();
					job.Iterations = (int)Math.Max(1, BlocksPerRun / blocks);

					var best = double.MaxValue;

					for (var repetition = 0; repetition < Repetitions; repetition++)
					{
						var start = Stopwatch.GetTimestamp();
						job.Run();
						best = Math.Min(best, (Stopwatch.GetTimestamp() - start) / (double)Stopwatch.Frequency);
					}

					Assert.AreEqual(0, ranManaged, "A flatten job ran as managed code: is Burst enabled and compiled?");

					var nanoseconds = best * 1e9 / ((double)blocks * job.Iterations);
					report.AppendLine(FormattableString.Invariant(
						$"| {input} | {structurals / (double)blocks:F1} | {mode} | {(mode == Mode.Bits ? "-" : threshold.ToString())} | {nanoseconds:F2} |"));
				}
			}

			TestContext.WriteLine(report.ToString());
			UnityEngine.Debug.Log("FLATTEN" + Environment.NewLine + report);

			var path = Environment.GetEnvironmentVariable("UVJSON_BENCHMARK_OUT");
			if (string.IsNullOrEmpty(path) == false)
				File.AppendAllText(path, Environment.NewLine + report);
		}

		[BurstCompile(DisableSafetyChecks = true)]
		private unsafe struct MaskJob : IJob
		{
			[NativeDisableUnsafePtrRestriction] public byte* Data;
			public int Length;
			[NativeDisableUnsafePtrRestriction] public ulong* Masks;
			[NativeDisableUnsafePtrRestriction] public int* RanManaged;

			public void Execute()
			{
				MarkManaged();

				var tail = stackalloc byte[JsonBlockReader<Utf8CodeUnits>.TailBufferBytes];
				var reader = new JsonBlockReader<Utf8CodeUnits>(Data, Length, tail);
				var scanner = new JsonStructuralScanner();
				var index = 0;

				while (reader.TryNext(out var block, out _))
				{
					Utf8CharacterClassifier.Classify(block, out var characters);
					scanner.Next(characters, out var masks);
					Masks[index++] = masks.Structural;
				}
			}

			[BurstDiscard]
			private void MarkManaged() => *RanManaged = 1;
		}

		[BurstCompile(DisableSafetyChecks = true)]
		private unsafe struct FlattenJob : IJob
		{
			[NativeDisableUnsafePtrRestriction] public ulong* Masks;
			public int Blocks;
			public Mode Mode;
			public int Threshold;
			public int Iterations;
			[NativeDisableUnsafePtrRestriction] public uint* Window;
			[NativeDisableUnsafePtrRestriction] public long* Sink;
			[NativeDisableUnsafePtrRestriction] public int* RanManaged;

			public void Execute()
			{
				MarkManaged();

				var sink = 0L;

				for (var iteration = 0; iteration < Iterations; iteration++)
				{
					var output = Window;

					for (var b = 0; b < Blocks; b++)
					{
						var bits = Masks[b];
						var count = math.countbits(bits);
						var position = (uint)(b * 64);

						if (Mode == Mode.Avx2 && count > Threshold)
							output = JsonStructuralIndexer.FlattenBytesAvx2(output, position, bits, count);
						else if (Mode == Mode.Sse41 && count > Threshold)
							output = JsonStructuralIndexer.FlattenBytesSse41(output, position, bits, count);
						else
							output = JsonStructuralIndexer.FlattenBits(output, position, bits, count);

						if (output - Window >= WindowEntries)
						{
							// The last entry too, so the stores are observable
							sink += output[-1];
							output = Window;
						}
					}

					sink += output - Window;
				}

				*Sink += sink;
			}

			[BurstDiscard]
			private void MarkManaged() => *RanManaged = 1;
		}
	}
}
