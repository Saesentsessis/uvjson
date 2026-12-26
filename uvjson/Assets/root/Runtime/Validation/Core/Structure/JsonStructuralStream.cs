using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Validation.Core.Structure
{
	/// <summary>
	/// Stage 1 as a pull stream: reads the input in blocks, classifies and scans them, and hands stage 2 their
	/// structural positions, one block at a time (<see cref="NextBlock"/>) or as a window of flattened entries
	/// (<see cref="Refill"/>).
	/// </summary>
	/// <remarks>
	/// <para>Every structural also carries an escape flag: whether a slow unit (<see cref="JsonBlockMasks.Slow"/>: an
	/// escaped unit, or a control character or multi-unit character inside a string) lies between it and the previous
	/// structural. Between a string's opening quote and the next structural there is only the rest of that string and
	/// whitespace, so stage 2 reads the flag of the token after a string: a flagged string (or one followed by the end
	/// of input) goes through the scalar <see cref="JsonScanner{TUnits}.SkipString"/>, which validates its escapes and
	/// reports the exact error. Every other string is valid as stage 1 found it.</para>
	/// <para>The flag is a carry: adding the escaped units to the mask of non-structural units carries each run that
	/// holds an escaped unit into the structural that ends the run. The carry out of bit 63 goes into the next
	/// block.</para>
	/// </remarks>
	internal unsafe struct JsonStructuralStream<TUnits> where TUnits : struct, ICodeUnits
	{
		/// <summary>Set on an entry when a slow unit lies between it and the previous structural.</summary>
		public const uint EscapeFlag = 0x8000_0000;

		/// <summary>The unit index of an entry.</summary>
		public const uint PositionMask = 0x7FFF_FFFF;

		/// <summary>Blocks one <see cref="Refill"/> reads at most (more only while it has found no structural).</summary>
		public const int WindowBlocks = 64;

		/// <summary>Entries a <see cref="Refill"/> window must hold: one per unit, plus the flattening slack.</summary>
		public const int WindowEntries = WindowBlocks * JsonBlockReader<TUnits>.BlockUnits + JsonStructuralIndexer.Slack;

		private JsonBlockReader<TUnits> _reader;
		private JsonStructuralScanner _scanner;

		// 1 when the previous block ended in a run of non-structural units holding an escaped unit
		private ulong _escapeCarry;

		// The Unicode check's carry (UTF-8: the previous block's last bytes; UTF-16: a trailing high surrogate)
		private JsonUnicodeState _unicode;

		// The previous block's escaped 'u' units: their hex digits may lie in this block
		private ulong _previousUnicodeEscapes;

		/// <param name="data">The input; readable for <paramref name="length"/> units, no padding needed.</param>
		/// <param name="length">Length of the input in code units.</param>
		/// <param name="tailBuffer">At least <see cref="JsonBlockReader{TUnits}.TailBufferBytes"/> writable bytes.</param>
		/// <param name="start">Unit index to start at (past a byte-order mark); positions stay absolute.</param>
		public JsonStructuralStream(byte* data, int length, byte* tailBuffer, int start = 0)
		{
			_reader = new JsonBlockReader<TUnits>(data, length, tailBuffer, start);
			_scanner = default;
			_escapeCarry = 0;
			_unicode = default;
			_previousUnicodeEscapes = 0;
		}

		/// <summary>
		/// The next block's structural mask and escape flags (a subset of it), with the unit index of its bit 0. False
		/// after the last block.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool NextBlock(out uint position, out ulong structural, out ulong escapeFlags)
		{
			position = (uint)_reader.Position;

			if (_reader.TryNext(out var block, out _) == false)
			{
				structural = 0;
				escapeFlags = 0;
				return false;
			}

			var units = default(TUnits);
			units.Classify(block, out var characters);

			// Only ill-formed characters send a string to the scalar scan
			var unicodeErrors = units.UnicodeErrors(block, characters, ref _unicode);
			characters.Unicode = unicodeErrors;

			_scanner.Next(characters, out var masks);

			// Escapes: only invalid ones and possible surrogate escapes send a string to the scalar scan. Blocks with no
			// escape skip it, unless the previous block ended within four units of a "\u"
			if (masks.Escaped != 0 || (_previousUnicodeEscapes >> 60) != 0)
			{
				var check = EscapeErrors(block, masks.Escaped, _previousUnicodeEscapes);

				masks.Slow |= check.Errors;
				_previousUnicodeEscapes = check.UnicodeEscapes;
			}
			else
			{
				_previousUnicodeEscapes = 0;
			}

			structural = masks.Structural;

			// Most blocks have nothing slow and no carry pending: no flags
			if ((masks.Slow | _escapeCarry) == 0)
			{
				escapeFlags = 0;
				return true;
			}

			var others = ~structural;
			var sum = others + (masks.Slow & others);
			var total = sum + _escapeCarry;

			_escapeCarry = (sum < others) | (total < sum) ? 1ul : 0ul;
			escapeFlags = total & structural;
			return true;
		}

		/// <summary>
		/// Flattens the next blocks into <paramref name="window"/> (<see cref="WindowEntries"/> entries): each entry is
		/// a unit index, plus <see cref="EscapeFlag"/>. Reads <see cref="WindowBlocks"/> blocks, or more while none of
		/// them has a structural. Returns the end of the entries, which is <paramref name="window"/> only at the end of
		/// input.
		/// </summary>
		/// <remarks>Not inlined: stage 2 calls it once per window, and its vector constants stay out of stage 2's
		/// registers.</remarks>
		/// <remarks>Works on a copy of the stream in locals and writes it back once: through <c>this</c>, every field
		/// would be loaded and stored on every block (nothing it calls takes the copy's address).</remarks>
		[MethodImpl(MethodImplOptions.NoInlining)]
		public uint* Refill(uint* window)
		{
			var stream = this;
			var output = window;

			if (stream.NextBlock(out var position, out var structural, out var escapeFlags) == false)
			{
				this = stream;
				return output;
			}

			var nextPosition = 0u;
			var nextStructural = 0ul;
			var nextFlags = 0ul;

			// Pipelined by one block: the next block is classified and scanned before this one is flattened, so the
			// two overlap. A block is read while fewer than WindowBlocks are, or while nothing is written yet (this
			// block included); every block read is flattened here
			for (var blocks = 1;; blocks++)
			{
				var more = (blocks < WindowBlocks || (output == window && structural == 0)) &&
				           stream.NextBlock(out nextPosition, out nextStructural, out nextFlags);

				var start = output;
				output = JsonStructuralIndexer.Flatten(output, position, structural);

				if (escapeFlags != 0)
					MarkEscapeFlags(start, structural, escapeFlags);

				if (more == false)
					break;

				position = nextPosition;
				structural = nextStructural;
				escapeFlags = nextFlags;
			}

			this = stream;
			return output;
		}

		private struct EscapeCheck
		{
			public ulong Errors;
			public ulong UnicodeEscapes;
		}

		/// <summary>
		/// The units of the block that make an escape need the scalar scan: an escaped unit that starts no valid escape,
		/// a non-hex unit among the four after an escaped 'u', and the first digit of a "\u" escape when it is 'd' or
		/// 'D' (a possible surrogate, which the scalar scan pairs). Every one lies inside the string or on its closing
		/// quote, so it flags the token after the string.
		/// </summary>
		/// <remarks>Static and returning by value, so the stream's fields stay in registers in <see cref="Refill"/>;
		/// inlined, so a block with an escape saves no registers around a call (measured on escape-heavy text).
		/// <paramref name="previous"/> is the previous block's escaped 'u' units; the result carries this block's.</remarks>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static EscapeCheck EscapeErrors(byte* block, ulong escaped, ulong previous)
		{
			default(TUnits).ClassifyEscapes(block, out var classes);

			var unicode = escaped & classes.Unicode;
			var errors = escaped & ~(classes.Simple | classes.Unicode);

			// The unit after each escaped 'u' (a 'u' at the previous block's bit 63 included), where a 'd' or 'D' may
			// start a surrogate
			var first = (unicode << 1) | (previous >> 63);

			// The four units after each escaped 'u' must be hex digits: the first spread over the next three, plus
			// the reach of the previous block's 'u's at bits 60-62 (carry bit i: a 'u' at bit 60 + j for some j >= i)
			var digits = first | (first << 1);
			digits |= digits << 2;

			var carry = previous >> 60;
			carry |= carry >> 1;
			carry |= carry >> 2;

			EscapeCheck check;
			check.Errors = errors | ((digits | carry) & ~classes.Hex) | (first & classes.D);
			check.UnicodeEscapes = unicode;
			return check;
		}

		// Sets the flag on the entry of every flagged bit: its rank among the block's structural bits
		private static void MarkEscapeFlags(uint* entries, ulong structural, ulong escapeFlags)
		{
			do
			{
				var below = (1ul << math.tzcnt(escapeFlags)) - 1;

				entries[math.countbits(structural & below)] |= EscapeFlag;
				escapeFlags &= escapeFlags - 1;
			}
			while (escapeFlags != 0);
		}
	}
}
