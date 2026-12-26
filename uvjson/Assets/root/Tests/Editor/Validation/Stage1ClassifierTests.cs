using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Saesentsessis.Json.Schema.Validation.Core.Structure;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// Stage 1 for UTF-8 (<see cref="Utf8CharacterClassifier"/>, <see cref="JsonStructuralScanner"/>,
	/// <see cref="JsonStructuralIndexer"/>) against a character-by-character reference, for every instruction set
	/// the Editor can run: AVX2 and SSE2 under Burst, scalar under Burst and as managed code. NEON is only compiled.
	/// </summary>
	public unsafe class Stage1ClassifierTests
	{
		private const int Block = JsonBlockReader<Utf8CodeUnits>.BlockUnits;

		public enum Isa
		{
			Dispatch,
			Avx2,
			Ssse3,
			Sse2,
			Scalar
		}

		private static readonly Isa[] AllIsas = { Isa.Dispatch, Isa.Avx2, Isa.Ssse3, Isa.Sse2, Isa.Scalar };

		[Test]
		public void RandomJsonAlphabet_MatchesReference()
		{
			// Heavy on the characters that interact: quotes, backslash runs, operators, whitespace, scalars
			const string alphabet = "\"\"\\\\\\{}[]:, \t\n\rab1-é\u0001";
			var random = new Random(1234);

			for (var input = 0; input < 400; input++)
			{
				var length = random.Next(0, 400);
				var builder = new StringBuilder(length);

				for (var i = 0; i < length; i++)
					builder.Append(alphabet[random.Next(alphabet.Length)]);

				CheckAll(Encoding.UTF8.GetBytes(builder.ToString()));
			}
		}

		[Test]
		public void BackslashRunsAcrossBlocks_MatchReference()
		{
			// Runs of 1 to 130 backslashes ending at every offset around the first block boundary
			for (var run = 1; run <= 130; run += run < 10 ? 1 : 17)
			for (var end = 50; end < 80; end++)
			{
				var bytes = new byte[end + 4];
				bytes.AsSpan().Fill((byte)'a');
				bytes[0] = (byte)'"';

				for (var i = Math.Max(1, end - run); i < end; i++)
					bytes[i] = (byte)'\\';

				bytes[end] = (byte)'"';
				bytes[end + 1] = (byte)',';
				CheckAll(bytes);
			}
		}

		[Test]
		public void DifferentialInputs_MatchReference()
		{
			foreach (var (_, json) in DifferentialInputs.BlockBoundaries())
				CheckAll(Encoding.UTF8.GetBytes(json));

			foreach (var json in DifferentialInputs.NonAsciiAndEscapes)
				CheckAll(Encoding.UTF8.GetBytes(json));

			foreach (var path in new[] { "Data/Monkey.json", "Data/Int64_array_x1024_full_range.json" })
				CheckAll(File.ReadAllBytes(TestUtils.GetSamplePath(path)));
		}

		[Test]
		public void ConformanceCorpus_MatchesReference()
		{
			var folder = ConformanceTests.FindCorpus();

			if (folder == null)
				Assert.Ignore("JSONTestSuite corpus not found.");

			foreach (var path in Directory.GetFiles(folder, "*.json"))
				CheckAll(File.ReadAllBytes(path));
		}

		[Test]
		public void PrefixXor_IsTheRunningParity()
		{
			var random = new Random(99);

			for (var i = 0; i < 1000; i++)
			{
				var bits = (ulong)random.Next() << 40 ^ (ulong)random.Next() << 20 ^ (ulong)random.Next();
				var expected = 0ul;
				var parity = 0ul;

				for (var bit = 0; bit < 64; bit++)
				{
					parity ^= (bits >> bit) & 1;
					expected |= parity << bit;
				}

				Assert.AreEqual(expected, JsonStructuralScanner.PrefixXor(bits));
			}
		}

		#region Checking

		private static void CheckAll(byte[] input)
		{
			var expected = Reference(input);
			var blocks = expected.Structural.Length;

			using var data = new NativeArray<byte>(Math.Max(1, input.Length), Allocator.TempJob);
			NativeArray<byte>.Copy(input, data, input.Length);

			foreach (var isa in AllIsas)
			{
				// Burst, then the same job as managed code (where only the scalar path exists)
				foreach (var burst in new[] { true, false })
				{
					using var masks = new NativeArray<ulong>(blocks * 4 + 1, Allocator.TempJob);
					using var indices = new NativeArray<uint>(blocks * Block + JsonStructuralIndexer.Slack,
						Allocator.TempJob);
					using var state = new NativeArray<int>(3, Allocator.TempJob);

					var job = new ClassifyJob
					{
						Data = (byte*)data.GetUnsafeReadOnlyPtr(),
						Length = input.Length,
						Isa = isa,
						Masks = (ulong*)masks.GetUnsafePtr(),
						Indices = (uint*)indices.GetUnsafePtr(),
						State = (int*)state.GetUnsafePtr()
					};

					if (burst)
						job.Run();
					else
						job.Execute();

					var supported = state[0] == 1;
					var ranBurst = state[2] == 0;

					// Managed code reports AVX2 and SSE2 unsupported; under Burst the Editor (x64) has both
					if (supported == false)
					{
						Assert.IsFalse(burst && isa != Isa.Scalar, $"{isa} unsupported under Burst.");
						continue;
					}

					if (burst)
						Assert.IsTrue(ranBurst, "The classifier job ran as managed code: is Burst compiled?");

					var label = $"{isa} {(burst ? "Burst" : "managed")}, input {Describe(input)}";

					for (var block = 0; block < blocks; block++)
					{
						AssertMask(expected.Structural[block], masks[block * 4], "structural", block, label);
						AssertMask(expected.Quote[block], masks[block * 4 + 1], "quote", block, label);
						AssertMask(expected.Escaped[block], masks[block * 4 + 2], "escaped", block, label);
						AssertMask(expected.Slow[block], masks[block * 4 + 3], "slow", block, label);
					}

					Assert.AreEqual(expected.EndsInString, masks[blocks * 4] != 0, $"Ends in a string; {label}");

					var structuralPositions = new List<uint>();

					for (var block = 0; block < blocks; block++)
					for (var bit = 0; bit < 64; bit++)
						if (((expected.Structural[block] >> bit) & 1) != 0)
							structuralPositions.Add((uint)(block * Block + bit));

					Assert.AreEqual(structuralPositions.Count, state[1], $"Index count; {label}");

					for (var i = 0; i < structuralPositions.Count; i++)
						Assert.AreEqual(structuralPositions[i], indices[i], $"Index {i}; {label}");
				}
			}
		}

		private static void AssertMask(ulong expected, ulong actual, string mask, int block, string label)
		{
			if (expected != actual)
				Assert.Fail($"{mask} mask of block {block}: expected {expected:X16}, got {actual:X16} " +
				            $"(differs at bits {expected ^ actual:X16}); {label}");
		}

		private static string Describe(byte[] input)
		{
			var text = Encoding.UTF8.GetString(input);
			return text.Length <= 200 ? text : text.Substring(0, 200) + "…";
		}

		[BurstCompile(DisableSafetyChecks = true)]
		internal struct ClassifyJob : IJob
		{
			[NativeDisableUnsafePtrRestriction] public byte* Data;
			public int Length;
			public Isa Isa;

			// Four masks per block, then 1 when the input ends inside a string
			[NativeDisableUnsafePtrRestriction] public ulong* Masks;
			[NativeDisableUnsafePtrRestriction] public uint* Indices;

			// [0] instruction set supported, [1] index count, [2] 1 when run as managed code
			[NativeDisableUnsafePtrRestriction] public int* State;

			public void Execute()
			{
				MarkManaged();

				var tail = stackalloc byte[JsonBlockReader<Utf8CodeUnits>.TailBufferBytes];
				var reader = new JsonBlockReader<Utf8CodeUnits>(Data, Length, tail);
				var scanner = new JsonStructuralScanner();
				var output = Indices;
				var masks = Masks;

				State[0] = 1;

				while (true)
				{
					var position = (uint)reader.Position;

					if (reader.TryNext(out var block, out _) == false)
						break;

					JsonCharacterMasks characters;
					var supported = true;

					switch (Isa)
					{
						case Isa.Avx2:
							supported = Utf8CharacterClassifier.ClassifyAvx2(block, out characters);
							break;
						case Isa.Ssse3:
							supported = Utf8CharacterClassifier.ClassifySsse3(block, out characters);
							break;
						case Isa.Sse2:
							supported = Utf8CharacterClassifier.ClassifySse2(block, out characters);
							break;
						case Isa.Scalar:
							Utf8CharacterClassifier.ClassifyScalar(block, out characters);
							break;
						default:
							Utf8CharacterClassifier.Classify(block, out characters);
							break;
					}

					if (supported == false)
					{
						State[0] = 0;
						return;
					}

					scanner.Next(characters, out var blockMasks);

					*masks++ = blockMasks.Structural;
					*masks++ = blockMasks.Quote;
					*masks++ = blockMasks.Escaped;
					*masks++ = blockMasks.Slow;

					output = JsonStructuralIndexer.Flatten(output, position, blockMasks.Structural);
				}

				*masks = scanner.IsInString ? 1ul : 0ul;
				State[1] = (int)(output - Indices);
			}

			[BurstDiscard]
			private void MarkManaged() => State[2] = 1;
		}

		#endregion

		#region Reference

		private struct ReferenceMasks
		{
			public ulong[] Structural;
			public ulong[] Quote;
			public ulong[] Escaped;
			public ulong[] Slow;
			public bool EndsInString;
		}

		/// <summary>
		/// The stage 1 masks, one character at a time, over the input padded with spaces to whole blocks. Escapes
		/// count everywhere (a backslash outside a string still escapes the next character), as in the bit algorithm.
		/// </summary>
		private static ReferenceMasks Reference(byte[] input)
		{
			var blocks = (input.Length + Block - 1) / Block;
			var result = new ReferenceMasks
			{
				Structural = new ulong[blocks],
				Quote = new ulong[blocks],
				Escaped = new ulong[blocks],
				Slow = new ulong[blocks]
			};

			var escapeNext = false;
			var inString = false;
			var previousNonQuoteScalar = false;

			for (var i = 0; i < blocks * Block; i++)
			{
				var c = i < input.Length ? input[i] : (byte)' ';
				var bit = 1ul << (i % Block);
				var block = i / Block;

				var escaped = escapeNext;
				escapeNext = c == '\\' && escaped == false;

				var isQuote = c == '"' && escaped == false;
				var inTail = inString;

				if (isQuote)
					inString = inString == false;

				var isOperator = c is (byte)'{' or (byte)'}' or (byte)'[' or (byte)']' or (byte)':' or (byte)',';
				var isWhitespace = c is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\r';
				var isScalar = isOperator == false && isWhitespace == false;
				var scalarStart = isScalar && previousNonQuoteScalar == false;
				previousNonQuoteScalar = isScalar && isQuote == false;

				if ((isOperator || scalarStart) && inTail == false)
					result.Structural[block] |= bit;

				if (isQuote)
					result.Quote[block] |= bit;

				if (escaped)
					result.Escaped[block] |= bit;

				// Control characters and bytes of multi-byte characters inside strings (escapes are checked after the
				// scanner, in the stream)
				if (inTail && (c < 0x20 || c >= 0x80))
					result.Slow[block] |= bit;
			}

			result.EndsInString = inString;
			return result;
		}

		#endregion
	}
}
