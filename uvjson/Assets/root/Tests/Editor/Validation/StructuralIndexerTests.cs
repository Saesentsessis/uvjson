using System;
using System.Collections.Generic;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Validation.Core.Structure;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// <see cref="JsonStructuralIndexer"/>: the dispatch, the tzcnt path and the byte-at-a-time AVX2 and SSE4.1 paths,
	/// under Burst and as managed code (where the byte paths fall back to tzcnt), against a bit-by-bit reference:
	/// the entries, the returned end, and nothing written past <see cref="JsonStructuralIndexer.Slack"/>.
	/// </summary>
	public unsafe class StructuralIndexerTests
	{
		public enum Path
		{
			Dispatch,
			Bits,
			BytesAvx2,
			BytesSse41
		}

		private const int Capacity = 64 + JsonStructuralIndexer.Slack;
		private const uint Sentinel = 0xDEADBEEF;

		[Test]
		public void Masks_MatchReference([Values] Path path, [Values(true, false)] bool burst)
		{
			var random = new Random(20261130);
			var masks = new List<ulong> { 0, ulong.MaxValue };

			// Every density, 40 random masks each
			for (var density = 0; density <= 64; density++)
			for (var i = 0; i < 40; i++)
				masks.Add(RandomMask(random, density));

			// Every byte value at every byte, and repeated across all eight
			for (var b = 0UL; b < 256; b++)
			{
				for (var k = 0; k < 8; k++)
					masks.Add(b << (8 * k));

				masks.Add(b * 0x0101010101010101UL);
			}

			var positions = new uint[masks.Count];
			for (var i = 0; i < positions.Length; i++)
				positions[i] = (uint)random.Next(0, 1 << 30);

			var output = new uint[masks.Count * Capacity];
			var counts = new int[masks.Count];
			var state = new int[1];

			for (var i = 0; i < output.Length; i++)
				output[i] = Sentinel;

			var maskArray = masks.ToArray();

			fixed (ulong* masksPtr = maskArray)
			fixed (uint* positionsPtr = positions)
			fixed (uint* outputPtr = output)
			fixed (int* countsPtr = counts)
			fixed (int* statePtr = state)
			{
				var job = new FlattenJob
				{
					Masks = masksPtr,
					Positions = positionsPtr,
					Count = maskArray.Length,
					Path = path,
					Output = outputPtr,
					Written = countsPtr,
					RanManaged = statePtr
				};

				if (burst)
				{
					job.Run();
					Assert.AreEqual(0, state[0], "The flatten job ran as managed code: is Burst compiled?");
				}
				else
					job.Execute();
			}

			for (var m = 0; m < maskArray.Length; m++)
			{
				var mask = maskArray[m];
				var expected = new List<uint>();

				for (var bit = 0; bit < 64; bit++)
					if ((mask >> bit & 1) != 0)
						expected.Add(positions[m] + (uint)bit);

				var at = m * Capacity;
				Assert.AreEqual(expected.Count, counts[m], $"{path}: returned end for mask {mask:X16}");

				for (var i = 0; i < expected.Count; i++)
					if (output[at + i] != expected[i])
						Assert.Fail($"{path}: entry {i} of mask {mask:X16} is {output[at + i]}, expected {expected[i]}");

				for (var i = expected.Count + JsonStructuralIndexer.Slack; i < Capacity; i++)
					if (output[at + i] != Sentinel)
						Assert.Fail($"{path}: mask {mask:X16} wrote entry {i}, past the slack");
			}
		}

		private static ulong RandomMask(Random random, int density)
		{
			var mask = 0UL;

			for (var set = 0; set < density;)
			{
				var bit = 1UL << random.Next(64);

				if ((mask & bit) == 0)
				{
					mask |= bit;
					set++;
				}
			}

			return mask;
		}

		[BurstCompile(CompileSynchronously = true, DisableSafetyChecks = true)]
		internal struct FlattenJob : IJob
		{
			[NativeDisableUnsafePtrRestriction] public ulong* Masks;
			[NativeDisableUnsafePtrRestriction] public uint* Positions;
			public int Count;
			public Path Path;
			[NativeDisableUnsafePtrRestriction] public uint* Output;
			[NativeDisableUnsafePtrRestriction] public int* Written;
			[NativeDisableUnsafePtrRestriction] public int* RanManaged;

			public void Execute()
			{
				MarkManaged();

				for (var m = 0; m < Count; m++)
				{
					var output = Output + m * Capacity;
					var bits = Masks[m];
					var count = Unity.Mathematics.math.countbits(bits);
					uint* end;

					switch (Path)
					{
						case Path.Bits:
							end = JsonStructuralIndexer.FlattenBits(output, Positions[m], bits, count);
							break;
						case Path.BytesAvx2:
							end = JsonStructuralIndexer.FlattenBytesAvx2(output, Positions[m], bits, count);
							break;
						case Path.BytesSse41:
							end = JsonStructuralIndexer.FlattenBytesSse41(output, Positions[m], bits, count);
							break;
						default:
							end = JsonStructuralIndexer.Flatten(output, Positions[m], bits);
							break;
					}

					Written[m] = (int)(end - output);
				}
			}

			[BurstDiscard]
			private void MarkManaged() => *RanManaged = 1;
		}
	}
}
