using System.Collections.Generic;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Saesentsessis.Json.Schema.Validation.Core.Structure;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// <see cref="JsonBlockReader{TUnits}"/>: full blocks point into the input, the last partial block is a padded
	/// copy, the blocks cover the input exactly, and nothing past either end is read (guard pages).
	/// </summary>
	public unsafe class BlockReaderTests
	{
		private const int Block = JsonBlockReader<Utf8CodeUnits>.BlockUnits;

		[Test]
		public void Utf8_BlocksCoverTheInputExactly()
		{
			using var memory = new GuardedMemory(4 * Block);

			for (var length = 0; length <= 3 * Block + 1; length++)
			{
				var bytes = Pattern(length, 1);

				Check<Utf8CodeUnits>(memory.PlaceAtEnd(bytes), bytes, length);
				Check<Utf8CodeUnits>(memory.PlaceAtStart(bytes), bytes, length);
			}
		}

		[Test]
		public void Utf16_BlocksCoverTheInputExactly()
		{
			using var memory = new GuardedMemory(4 * Block * 2);

			for (var length = 0; length <= 3 * Block + 1; length++)
			{
				var bytes = Pattern(length, 2);

				Check<Utf16CodeUnits>(memory.PlaceAtEnd(bytes), bytes, length);
				Check<Utf16CodeUnits>(memory.PlaceAtStart(bytes), bytes, length);
			}
		}

		private static unsafe void Check<TUnits>(byte* data, byte[] expected, int length)
			where TUnits : struct, ICodeUnits
		{
			var bytesPerUnit = default(TUnits).BytesPerUnit;
			var tail = stackalloc byte[JsonBlockReader<TUnits>.TailBufferBytes];
			var reader = new JsonBlockReader<TUnits>(data, length, tail);
			var covered = new List<byte>();
			var blocks = 0;

			while (true)
			{
				var position = reader.Position;

				if (reader.TryNext(out var block, out var validUnits) == false)
					break;

				blocks++;

				if (validUnits == Block)
				{
					Assert.IsTrue(block == data + position * bytesPerUnit, $"Length {length}: a full block was copied.");
				}
				else
				{
					Assert.IsTrue(block == tail, $"Length {length}: the partial block isn't the tail buffer.");
					Assert.AreEqual(length, position + validUnits, $"Length {length}: a partial block before the end.");

					for (var unit = validUnits; unit < Block; unit++)
						Assert.AreEqual(' ', default(TUnits).Load(block, unit), $"Length {length}: padding unit {unit}.");
				}

				for (var i = 0; i < validUnits * bytesPerUnit; i++)
					covered.Add(block[i]);
			}

			Assert.AreEqual((length + Block - 1) / Block, blocks, $"Length {length}: block count.");
			Assert.AreEqual(length, reader.Position, $"Length {length}: final position.");
			CollectionAssert.AreEqual(expected, covered, $"Length {length}: the blocks don't reproduce the input.");
		}

		// Non-space units, so padding can't be mistaken for input
		private static byte[] Pattern(int units, int bytesPerUnit)
		{
			var bytes = new byte[units * bytesPerUnit];

			for (var i = 0; i < units; i++)
				bytes[i * bytesPerUnit] = (byte)('a' + i % 26);

			return bytes;
		}
	}
}
