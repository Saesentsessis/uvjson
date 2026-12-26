using System;
using System.Collections.Generic;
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
	/// Stage 1's UTF-8 check (<see cref="Utf8Validator"/>, step 4g) against a byte-by-byte reference decoder, for AVX2
	/// and SSSE3 under Burst and the dispatch: no error on valid UTF-8, and the first error at the first ill-formed
	/// sequence or within the three bytes after its start.
	/// </summary>
	/// <remarks>The end-to-end verdicts are held to the scalar scan by the differential tests; this pins down the
	/// detection itself, per instruction set (the Editor's dispatch only runs AVX2).</remarks>
	public unsafe class Utf8ValidatorTests
	{
		private const int Block = JsonBlockReader<Utf8CodeUnits>.BlockUnits;

		public enum Isa
		{
			Dispatch,
			Avx2,
			Ssse3
		}

		private static readonly Isa[] AllIsas = { Isa.Dispatch, Isa.Avx2, Isa.Ssse3 };

		// Code points at every length boundary and around the excluded ranges
		private static readonly int[] CodePoints =
		{
			0x00, 0x41, 0x7F, 0x80, 0x7FF, 0x800, 0xFFF, 0x1000, 0xD7FF, 0xE000, 0xFFFD, 0xFFFF, 0x10000, 0x3FFFF,
			0x40000, 0xFFFFF, 0x100000, 0x10FFFF, 0xE9, 0x416, 0x65E5, 0x1F600
		};

		[Test]
		public void ValidText_HasNoErrors()
		{
			var random = new Random(8642);

			for (var input = 0; input < 300; input++)
			{
				var builder = new StringBuilder();

				for (var i = random.Next(0, 120); i > 0; i--)
					builder.Append(char.ConvertFromUtf32(CodePoints[random.Next(CodePoints.Length)]));

				Check(Encoding.UTF8.GetBytes(builder.ToString()));
			}

			// Every code point of the first plane but surrogates, in one input
			var all = new StringBuilder();

			for (var c = 0; c < 0x10000; c++)
			{
				if (c < 0xD800 || c > 0xDFFF)
					all.Append((char)c);
			}

			Check(Encoding.UTF8.GetBytes(all.ToString()));
		}

		[Test]
		public void BrokenText_IsDetectedAtTheFirstIllFormedSequence()
		{
			byte[] breakers = { 0x80, 0x8F, 0xBF, 0xC0, 0xC1, 0xC2, 0xDF, 0xE0, 0xED, 0xEF, 0xF0, 0xF4, 0xF5, 0xFF, 0x41 };
			var random = new Random(97);

			for (var input = 0; input < 3000; input++)
			{
				var builder = new StringBuilder();

				for (var i = random.Next(1, 100); i > 0; i--)
					builder.Append(char.ConvertFromUtf32(CodePoints[random.Next(CodePoints.Length)]));

				var bytes = Encoding.UTF8.GetBytes(builder.ToString());

				// One to three bytes overwritten, removed or inserted
				var list = new List<byte>(bytes);

				for (var edits = random.Next(1, 4); edits > 0 && list.Count > 0; edits--)
				{
					var at = random.Next(list.Count);

					switch (random.Next(3))
					{
						case 0:
							list[at] = breakers[random.Next(breakers.Length)];
							break;
						case 1:
							list.RemoveAt(at);
							break;
						default:
							list.Insert(at, breakers[random.Next(breakers.Length)]);
							break;
					}
				}

				Check(list.ToArray());
			}
		}

		#region Checking

		private static void Check(byte[] input)
		{
			var blocks = (input.Length + Block - 1) / Block;
			var first = FirstIllFormed(input, out var cutByEnd);
			var masks = new ulong[Math.Max(1, blocks)];
			var state = new int[2];

			fixed (byte* data = input)
			fixed (ulong* masksPtr = masks)
			fixed (int* statePtr = state)
			{
				foreach (var isa in AllIsas)
				{
					Array.Clear(masks, 0, masks.Length);
					state[0] = 0;
					state[1] = 0;

					new ValidateJob { Data = data, Length = input.Length, Isa = isa, Masks = masksPtr, State = statePtr }
						.Run();

					Assert.AreEqual(0, state[1], "The validator job ran as managed code: is Burst compiled?");
					Assert.AreEqual(1, state[0], $"{isa} unsupported under Burst.");

					var firstError = -1;

					for (var block = 0; block < blocks && firstError < 0; block++)
					{
						if (masks[block] != 0)
							firstError = block * Block + Unity.Mathematics.math.tzcnt(masks[block]);
					}

					var label = $"{isa}, input {BitConverter.ToString(input)}";

					// A sequence the end of input cuts may go undetected: the string is unterminated then
					if (first < 0 || (cutByEnd && firstError < 0))
					{
						if (first < 0)
							Assert.AreEqual(-1, firstError, $"Error at {firstError} in valid UTF-8; {label}");

						continue;
					}

					Assert.GreaterOrEqual(firstError, first, $"Error before the first ill-formed sequence ({first}); {label}");
					Assert.LessOrEqual(firstError, first + 3, $"Error at {firstError}, sequence at {first}; {label}");
				}
			}
		}

		/// <summary>
		/// Start of the first ill-formed sequence (RFC 3629), or -1. <paramref name="cutByEnd"/>: that sequence is a
		/// valid prefix cut by the end of input.
		/// </summary>
		private static int FirstIllFormed(byte[] bytes, out bool cutByEnd)
		{
			cutByEnd = false;

			for (var i = 0; i < bytes.Length;)
			{
				int lead = bytes[i];
				int count, min, max;

				if (lead < 0x80) { i++; continue; }
				if (lead >= 0xC2 && lead <= 0xDF) { count = 1; min = 0x80; max = 0xBF; }
				else if (lead == 0xE0) { count = 2; min = 0xA0; max = 0xBF; }
				else if (lead == 0xED) { count = 2; min = 0x80; max = 0x9F; }
				else if (lead >= 0xE1 && lead <= 0xEF) { count = 2; min = 0x80; max = 0xBF; }
				else if (lead == 0xF0) { count = 3; min = 0x90; max = 0xBF; }
				else if (lead == 0xF4) { count = 3; min = 0x80; max = 0x8F; }
				else if (lead >= 0xF1 && lead <= 0xF3) { count = 3; min = 0x80; max = 0xBF; }
				else return i;

				for (var k = 1; k <= count; k++)
				{
					if (i + k >= bytes.Length)
					{
						cutByEnd = true;
						return i;
					}

					var b = bytes[i + k];

					if (b < min || b > max)
						return i;

					min = 0x80;
					max = 0xBF;
				}

				i += count + 1;
			}

			return -1;
		}

		[BurstCompile(CompileSynchronously = true, DisableSafetyChecks = true)]
		internal struct ValidateJob : IJob
		{
			[NativeDisableUnsafePtrRestriction] public byte* Data;
			public int Length;
			public Isa Isa;

			// One error mask per block
			[NativeDisableUnsafePtrRestriction] public ulong* Masks;

			// [0] 1 when the instruction set is supported, [1] 1 when run as managed code
			[NativeDisableUnsafePtrRestriction] public int* State;

			public void Execute()
			{
				MarkManaged();

				var tail = stackalloc byte[JsonBlockReader<Utf8CodeUnits>.TailBufferBytes];
				var reader = new JsonBlockReader<Utf8CodeUnits>(Data, Length, tail);
				var unicode = default(JsonUnicodeState);
				var masks = Masks;

				State[0] = 1;

				while (reader.TryNext(out var block, out _))
				{
					switch (Isa)
					{
						case Isa.Avx2:
							if (Unity.Burst.Intrinsics.X86.Avx2.IsAvx2Supported == false)
							{
								State[0] = 0;
								return;
							}

							*masks++ = Utf8Validator.ErrorsAvx2(block, ref unicode);
							break;
						case Isa.Ssse3:
							if (Unity.Burst.Intrinsics.X86.Ssse3.IsSsse3Supported == false)
							{
								State[0] = 0;
								return;
							}

							*masks++ = Utf8Validator.ErrorsSsse3(block, ref unicode);
							break;
						default:
							Utf8CharacterClassifier.Classify(block, out var characters);
							*masks++ = Utf8Validator.Errors(block, characters.Unicode, ref unicode);
							break;
					}
				}
			}

			[BurstDiscard]
			private void MarkManaged() => State[1] = 1;
		}

		#endregion
	}
}
