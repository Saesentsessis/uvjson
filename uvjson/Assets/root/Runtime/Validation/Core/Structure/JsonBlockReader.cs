using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Unity.Burst.CompilerServices;
#if UNITY_BURST_EXPERIMENTAL_PREFETCH_INTRINSIC
using Unity.Burst.Intrinsics;
#endif
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Json.Schema.Validation.Core.Structure
{
	/// <summary>
	/// Hands out the input to stage 1 in blocks of <see cref="BlockUnits"/> code units. Full blocks point into the
	/// input; the last, partial block is copied into a caller-owned buffer and padded with spaces. Every block can
	/// therefore be loaded whole, and nothing past the end of the input is read.
	/// </summary>
	/// <remarks>
	/// Spaces are whitespace, so the padding adds no structural character and opens no string or value. A string
	/// still open at the end stays open in the padding; stage 2 detects the end from the valid unit count.
	/// <para>
	/// With the scripting define <c>UNITY_BURST_EXPERIMENTAL_PREFETCH_INTRINSIC</c> (Burst's own gate for
	/// <c>Common.Prefetch</c>), each full block also prefetches the input <see cref="PrefetchDistanceBytes"/> ahead,
	/// while that is still inside the input. Measured on an i5-11400F (AVX2): stage 1 up to 4% faster, structural
	/// validation 2-5%, schema validation 0-3%. 2048 to 8192 bytes performed alike, shorter distances less well.
	/// Prefetching past the end made 65-byte documents 15 ns slower (a page walk per document, likely) and, through
	/// code layout, UTF-8 structural validation of integer arrays 30% slower; the bounds check removed both.
	/// </para>
	/// </remarks>
	internal unsafe struct JsonBlockReader<TUnits> where TUnits : struct, ICodeUnits
	{
		/// <summary>Code units per block: one bit per unit in a 64-bit mask.</summary>
		public const int BlockUnits = 64;

		/// <summary>Bytes the tail buffer must hold: one block of the widest code unit (UTF-16).</summary>
		public const int TailBufferBytes = BlockUnits * 2;

		/// <summary>How far ahead the opt-in prefetch reads, in bytes (see the remarks).</summary>
		public const int PrefetchDistanceBytes = 2048;

		private readonly byte* _data;
		private readonly int _length;
		private readonly byte* _tail;
		private int _position;

		/// <param name="data">The input; readable for <paramref name="length"/> units, no padding needed.</param>
		/// <param name="length">Length of the input in code units.</param>
		/// <param name="tailBuffer">At least <see cref="TailBufferBytes"/> writable bytes, e.g. on the stack.</param>
		/// <param name="start">Unit index of the first block (past a byte-order mark); positions stay absolute.</param>
		public JsonBlockReader(byte* data, int length, byte* tailBuffer, int start = 0)
		{
			_data = data;
			_length = length;
			_tail = tailBuffer;
			_position = start;
		}

		/// <summary>Unit index of the next block's first unit.</summary>
		public int Position => _position;

		/// <summary>
		/// The next block, or false after the last one. <paramref name="validUnits"/> is <see cref="BlockUnits"/>,
		/// except for a last, partial block, whose units from <paramref name="validUnits"/> on are padding spaces.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool TryNext(out byte* block, out int validUnits)
		{
			var remaining = _length - _position;

			if (Hint.Likely(remaining >= BlockUnits))
			{
				block = _data + (long)_position * default(TUnits).BytesPerUnit;
#if UNITY_BURST_EXPERIMENTAL_PREFETCH_INTRINSIC
				// Only inside the input: past its end a prefetch may hit an unmapped page and pay a page walk
				if (remaining >= BlockUnits + PrefetchDistanceBytes / default(TUnits).BytesPerUnit)
					Common.Prefetch(block + PrefetchDistanceBytes, Common.ReadWrite.Read);
#endif
				validUnits = BlockUnits;
				_position += BlockUnits;
				return true;
			}

			if (remaining > 0)
			{
				block = CopyTail(_data, _position, remaining, _tail);
				validUnits = remaining;
				_position = _length;
				return true;
			}

			block = null;
			validUnits = 0;
			return false;
		}

		// Once per input: kept out of the block loop. Static, so the reader's address doesn't escape and its fields can
		// stay in registers where it's a local
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static byte* CopyTail(byte* data, int position, int remaining, byte* tail)
		{
			var units = default(TUnits);

			UnsafeUtility.MemCpy(tail, data + (long)position * units.BytesPerUnit, (long)remaining * units.BytesPerUnit);
			units.FillSpaces(tail, remaining, BlockUnits - remaining);

			return tail;
		}
	}
}
