using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Saesentsessis.Json.Schema.Validation.Core.Structure;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// <see cref="Utf16CharacterClassifier"/> against a unit-by-unit reference, for every instruction set the Editor
	/// can run: AVX2 and SSE2 under Burst, scalar under Burst and as managed code. NEON is only compiled. The scanner
	/// after it is shared with UTF-8 (<see cref="Stage1ClassifierTests"/>).
	/// </summary>
	public unsafe class Stage1Utf16ClassifierTests
	{
		private const int Block = JsonBlockReader<Utf16CodeUnits>.BlockUnits;

		public enum Isa
		{
			Dispatch,
			Avx2,
			Sse2,
			Scalar
		}

		private static readonly Isa[] AllIsas = { Isa.Dispatch, Isa.Avx2, Isa.Sse2, Isa.Scalar };

		// The JSON characters, and units that narrow onto them or near them if the saturation is wrong: the same low
		// byte with a high byte set, 0x80 and up (packus saturates those as negative), surrogates
		private static readonly ushort[] Alphabet =
		{
			'"', '\\', '{', '}', '[', ']', ':', ',', ' ', '\t', '\n', '\r', 'a', '1', 0x0000, 0x007F, 0x0080, 0x00A0,
			0x00FF, 0x0100, 0x0122, 0x015C, 0x017B, 0x0120, 0x2022, 0x5C00, 0x7B00, 0x7FFF, 0x8000, 0x8020, 0x8022,
			0xFF09, 0xFF22, 0xFF5C, 0xFFFF, 0xD83D, 0xDE00, 0x205B, 0x003A + 0x0200
		};

		[Test]
		public void RandomUnits_MatchReference()
		{
			var random = new Random(2468);

			for (var input = 0; input < 400; input++)
			{
				var units = new ushort[random.Next(0, 300)];

				for (var i = 0; i < units.Length; i++)
					units[i] = Alphabet[random.Next(Alphabet.Length)];

				CheckAll(units);
			}
		}

		[Test]
		public void EveryUnitValue_MatchesReference()
		{
			// All 65536 values, one block of 64 at a time
			var units = new ushort[65536];

			for (var i = 0; i < units.Length; i++)
				units[i] = (ushort)i;

			CheckAll(units);
		}

		[Test]
		public void DifferentialInputs_MatchReference()
		{
			foreach (var (_, json) in DifferentialInputs.BlockBoundaries())
				CheckAll(json);

			foreach (var json in DifferentialInputs.NonAsciiAndEscapes)
				CheckAll(json);

			CheckAll(File.ReadAllText(TestUtils.GetSamplePath("Data/Monkey.json")));
		}

		[Test]
		public void ConformanceCorpus_MatchesReference()
		{
			var folder = ConformanceTests.FindCorpus();

			if (folder == null)
				Assert.Ignore("JSONTestSuite corpus not found.");

			// Lenient decoding: invalid UTF-8 becomes U+FFFD, which is just another non-ASCII unit here
			foreach (var path in Directory.GetFiles(folder, "*.json"))
				CheckAll(Encoding.UTF8.GetString(File.ReadAllBytes(path)));
		}

		#region Checking

		private static void CheckAll(string text)
		{
			var units = new ushort[text.Length];

			for (var i = 0; i < text.Length; i++)
				units[i] = text[i];

			CheckAll(units);
		}

		private static void CheckAll(ushort[] units)
		{
			var blocks = (units.Length + Block - 1) / Block;
			var expected = Reference(units, blocks);
			var actual = new ulong[blocks * 7];
			var state = new int[2];

			fixed (ushort* data = units)
			fixed (ulong* masks = actual)
			fixed (int* statePtr = state)
			{
				foreach (var isa in AllIsas)
				{
					foreach (var burst in new[] { true, false })
					{
						Array.Clear(actual, 0, actual.Length);
						state[0] = 0;
						state[1] = 0;

						var job = new ClassifyJob
						{
							Data = (byte*)data,
							Length = units.Length,
							Isa = isa,
							Masks = masks,
							State = statePtr
						};

						if (burst)
							job.Run();
						else
							job.Execute();

						// Managed code reports AVX2 and SSE2 unsupported; under Burst the Editor (x64) has both
						if (state[0] == 0)
						{
							Assert.IsFalse(burst && isa != Isa.Scalar, $"{isa} unsupported under Burst.");
							continue;
						}

						if (burst)
							Assert.AreEqual(0, state[1], "The classifier job ran as managed code: is Burst compiled?");

						for (var i = 0; i < expected.Length; i++)
						{
							if (expected[i] == actual[i])
								continue;

							string[] names = { "quote", "backslash", "operator", "whitespace", "control", "high surrogate", "low surrogate" };
							var block = i / 7;

							Assert.Fail($"{isa} {(burst ? "Burst" : "managed")}: {names[i % 7]} mask of block {block}: " +
							            $"expected {expected[i]:X16}, got {actual[i]:X16} (differs at bits " +
							            $"{expected[i] ^ actual[i]:X16}); units {Describe(units, block)}");
						}
					}
				}
			}
		}

		private static string Describe(ushort[] units, int block)
		{
			var builder = new StringBuilder();

			for (var i = block * Block; i < Math.Min(units.Length, (block + 1) * Block); i++)
				builder.Append(units[i].ToString("X4")).Append(' ');

			return builder.ToString();
		}

		/// <summary>
		/// Quote, backslash, operator, whitespace, control, high and low surrogate masks per block, unit by unit, padded with
		/// spaces.
		/// </summary>
		private static ulong[] Reference(ushort[] units, int blocks)
		{
			var masks = new ulong[blocks * 7];

			for (var i = 0; i < blocks * Block; i++)
			{
				var unit = i < units.Length ? units[i] : ' ';
				var bit = 1ul << (i % Block);
				var block = i / Block * 7;

				if (unit < 0x20)
					masks[block + 4] |= bit;

				if (unit >= 0xD800 && unit <= 0xDBFF)
					masks[block + 5] |= bit;

				if (unit >= 0xDC00 && unit <= 0xDFFF)
					masks[block + 6] |= bit;

				switch (unit)
				{
					case '"':
						masks[block] |= bit;
						break;
					case '\\':
						masks[block + 1] |= bit;
						break;
					case '{':
					case '}':
					case '[':
					case ']':
					case ':':
					case ',':
						masks[block + 2] |= bit;
						break;
					case ' ':
					case '\t':
					case '\n':
					case '\r':
						masks[block + 3] |= bit;
						break;
				}
			}

			return masks;
		}

		[BurstCompile(CompileSynchronously = true, DisableSafetyChecks = true)]
		internal struct ClassifyJob : IJob
		{
			[NativeDisableUnsafePtrRestriction] public byte* Data;
			public int Length;
			public Isa Isa;

			// Seven masks per block: quote, backslash, operator, whitespace, control, high and low surrogates
			[NativeDisableUnsafePtrRestriction] public ulong* Masks;

			// [0] 1 when the instruction set is supported, [1] 1 when run as managed code
			[NativeDisableUnsafePtrRestriction] public int* State;

			public void Execute()
			{
				MarkManaged();

				var tail = stackalloc byte[JsonBlockReader<Utf16CodeUnits>.TailBufferBytes];
				var reader = new JsonBlockReader<Utf16CodeUnits>(Data, Length, tail);
				var masks = Masks;

				State[0] = 1;

				while (reader.TryNext(out var block, out _))
				{
					JsonCharacterMasks characters;
					var supported = true;

					switch (Isa)
					{
						case Isa.Avx2:
							supported = Utf16CharacterClassifier.ClassifyAvx2(block, out characters);
							break;
						case Isa.Sse2:
							supported = Utf16CharacterClassifier.ClassifySse2(block, out characters);
							break;
						case Isa.Scalar:
							Utf16CharacterClassifier.ClassifyScalar(block, out characters);
							break;
						default:
							Utf16CharacterClassifier.Classify(block, out characters);
							break;
					}

					if (supported == false)
					{
						State[0] = 0;
						return;
					}

					*masks++ = characters.Quote;
					*masks++ = characters.Backslash;
					*masks++ = characters.Operator;
					*masks++ = characters.Whitespace;
					*masks++ = characters.Control;
					*masks++ = characters.Unicode;
					*masks++ = characters.UnicodeTrail;
				}
			}

			[BurstDiscard]
			private void MarkManaged() => State[1] = 1;
		}

		#endregion
	}
}
