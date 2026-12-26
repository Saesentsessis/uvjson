using System;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// <see cref="EscapeClassifier"/> (step 4g) against a byte-by-byte reference, per instruction set (step 4h): AVX2,
	/// SSSE3 and SSE2 under Burst, the loop under Burst and as managed code; UTF-16 through its dispatch (AVX2 narrowing
	/// under Burst, the clamping loop as managed code).
	/// </summary>
	public unsafe class EscapeClassifierTests
	{
		private const int Block = 64;

		public enum Path
		{
			Utf8Dispatch,
			Utf8Avx2,
			Utf8Ssse3,
			Utf8Sse2,
			Utf8Scalar,
			Utf16Dispatch
		}

		private static readonly Path[] AllPaths = (Path[])Enum.GetValues(typeof(Path));

		[Test]
		public void EveryByteValue_MatchesReference()
		{
			var units = new ushort[256];

			for (var i = 0; i < units.Length; i++)
				units[i] = (ushort)i;

			CheckAll(units);
		}

		[Test]
		public void RandomUnits_MatchReference()
		{
			// Escape characters, hex digits and near misses, and for UTF-16 the same low bytes with a high byte set
			ushort[] alphabet =
			{
				'"', '\\', '/', 'b', 'f', 'n', 'r', 't', 'u', 'd', 'D', '0', '9', 'a', 'A', 'F', 'g', 'G', 'x', ' ', 0x00,
				0x7F, 0x80, 0xFF, 0x0122, 0x0175, 0x0164, 0x5C00, 0xFF30, 0xD800
			};
			var random = new Random(1357);

			for (var input = 0; input < 200; input++)
			{
				var units = new ushort[Block * random.Next(1, 4)];

				for (var i = 0; i < units.Length; i++)
					units[i] = alphabet[random.Next(alphabet.Length)];

				CheckAll(units);
			}
		}

		private static void CheckAll(ushort[] units)
		{
			var bytes = new byte[units.Length];

			for (var i = 0; i < units.Length; i++)
				bytes[i] = (byte)units[i];

			var blocks = units.Length / Block;
			var actual = new ulong[blocks * 4];
			var state = new int[2];

			fixed (byte* utf8 = bytes)
			fixed (ushort* utf16 = units)
			fixed (ulong* masks = actual)
			fixed (int* statePtr = state)
			{
				foreach (var path in AllPaths)
				{
					var isUtf16 = path == Path.Utf16Dispatch;
					var expected = Reference(isUtf16, bytes, units);

					foreach (var burst in new[] { true, false })
					{
						Array.Clear(actual, 0, actual.Length);
						state[0] = 0;
						state[1] = 0;

						var job = new ClassifyJob
						{
							Data = isUtf16 ? (byte*)utf16 : utf8,
							Blocks = blocks,
							Path = path,
							Masks = masks,
							State = statePtr
						};

						if (burst)
							job.Run();
						else
							job.Execute();

						// Managed code has no AVX2 or SSE2 path
						if (state[0] == 0)
						{
							Assert.IsFalse(burst, $"{path} unsupported under Burst.");
							continue;
						}

						if (burst)
							Assert.AreEqual(0, state[1], "The classifier job ran as managed code: is Burst compiled?");

						string[] names = { "simple", "unicode", "hex", "d" };

						for (var i = 0; i < expected.Length; i++)
						{
							if (expected[i] != actual[i])
								Assert.Fail($"{path} {(burst ? "Burst" : "managed")}: {names[i % 4]} mask of block {i / 4}: " +
								            $"expected {expected[i]:X16}, got {actual[i]:X16}");
						}
					}
				}
			}
		}

		// Simple, unicode ('u'), hex and d masks per block; UTF-16 units of 0x100 and up are classified as 0xFF
		private static ulong[] Reference(bool isUtf16, byte[] bytes, ushort[] units)
		{
			var masks = new ulong[bytes.Length / Block * 4];

			for (var i = 0; i < bytes.Length; i++)
			{
				int c = isUtf16 ? (units[i] <= 0xFF ? units[i] : 0xFF) : bytes[i];
				var bit = 1ul << (i % Block);
				var block = i / Block * 4;

				if (c == '"' || c == '\\' || c == '/' || c == 'b' || c == 'f' || c == 'n' || c == 'r' || c == 't')
					masks[block] |= bit;

				if (c == 'u')
					masks[block + 1] |= bit;

				if ((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))
					masks[block + 2] |= bit;

				if (c == 'd' || c == 'D')
					masks[block + 3] |= bit;
			}

			return masks;
		}

		[BurstCompile(CompileSynchronously = true, DisableSafetyChecks = true)]
		internal struct ClassifyJob : IJob
		{
			[NativeDisableUnsafePtrRestriction] public byte* Data;
			public int Blocks;
			public Path Path;
			[NativeDisableUnsafePtrRestriction] public ulong* Masks;

			// [0] 1 when the path is supported, [1] 1 when run as managed code
			[NativeDisableUnsafePtrRestriction] public int* State;

			public void Execute()
			{
				MarkManaged();
				State[0] = 1;

				for (var block = 0; block < Blocks; block++)
				{
					JsonEscapeMasks masks;
					var supported = true;

					switch (Path)
					{
						case Path.Utf8Avx2:
							supported = EscapeClassifier.ClassifyUtf8Avx2(Data + block * 64, out masks);
							break;
						case Path.Utf8Ssse3:
							supported = EscapeClassifier.ClassifyUtf8Ssse3(Data + block * 64, out masks);
							break;
						case Path.Utf8Sse2:
							supported = EscapeClassifier.ClassifyUtf8Sse2(Data + block * 64, out masks);
							break;
						case Path.Utf8Scalar:
							EscapeClassifier.ClassifyUtf8Scalar(Data + block * 64, out masks);
							break;
						case Path.Utf16Dispatch:
							EscapeClassifier.ClassifyUtf16(Data + block * 128, out masks);
							break;
						default:
							EscapeClassifier.ClassifyUtf8(Data + block * 64, out masks);
							break;
					}

					if (supported == false)
					{
						State[0] = 0;
						return;
					}

					Masks[block * 4] = masks.Simple;
					Masks[block * 4 + 1] = masks.Unicode;
					Masks[block * 4 + 2] = masks.Hex;
					Masks[block * 4 + 3] = masks.D;
				}
			}

			[BurstDiscard]
			private void MarkManaged() => State[1] = 1;
		}
	}
}
