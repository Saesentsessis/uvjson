using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Validation.Core.Characters;

namespace Saesentsessis.Json.Schema.Validation.Core.Structure
{
	/// <summary>
	/// The encoding-independent half of stage 1: turns the raw <see cref="JsonCharacterMasks"/> of consecutive
	/// blocks into <see cref="JsonBlockMasks"/>, carrying escape, string and token state from block to block.
	/// </summary>
	/// <remarks>
	/// <para>The bit algorithms are simdjson's (escape scanner, quote parity by prefix XOR, scalar starts).</para>
	/// <para>Burst 1.8 exposes no carry-less multiply (no PCLMULQDQ on x86, no <c>vmull_p64</c> on ARM), so the
	/// prefix XOR is a six-step shift ladder. It doesn't depend on the previous block, so consecutive blocks
	/// overlap.</para>
	/// </remarks>
	internal struct JsonStructuralScanner
	{
		private const ulong OddBits = 0xAAAA_AAAA_AAAA_AAAA;

		// 1 when the last unit of the previous block was an unescaped backslash (it escapes unit 0)
		private ulong _nextIsEscaped;

		// All ones when the previous block ended inside a string, zero otherwise
		private ulong _inString;

		// 1 when the last unit of the previous block was part of a token other than a string
		private ulong _previousScalar;

		/// <summary>Whether the blocks so far end inside a string (an unterminated string at the end of input).</summary>
		public bool IsInString => _inString != 0;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void Next(in JsonCharacterMasks characters, out JsonBlockMasks masks)
		{
			var inString = NextInString(characters.Quote, characters.Backslash, out var quote, out var escaped);

			// Inside a string after its opening quote, closing quote included
			var stringTail = inString ^ quote;

			// A token starts at a unit that is neither an operator nor whitespace and doesn't follow such a unit
			// (other than a closing quote)
			var scalar = ~(characters.Operator | characters.Whitespace);
			var nonQuoteScalar = scalar & ~quote;
			var followsNonQuoteScalar = (nonQuoteScalar << 1) | _previousScalar;
			_previousScalar = nonQuoteScalar >> 63;

			masks.Structural = (characters.Operator | (scalar & ~followsNonQuoteScalar)) & ~stringTail;
			masks.Quote = quote;
			masks.Escaped = escaped;
			masks.Slow = (characters.Control | characters.Unicode) & stringTail;
		}

		/// <summary>
		/// Only the strings of the next block: set from an opening quote up to, not including, its closing quote. For text
		/// where nothing else is needed; <see cref="Next"/> does the same.
		/// </summary>
		/// <param name="unescapedQuote">The quotes that open or close a string.</param>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public ulong NextInString(ulong quote, ulong backslash, out ulong unescapedQuote, out ulong escaped)
		{
			escaped = NextEscaped(backslash);
			unescapedQuote = quote & ~escaped;

			// Quote parity
			var inString = PrefixXor(unescapedQuote) ^ _inString;
			_inString = (ulong)((long)inString >> 63);
			return inString;
		}

		/// <summary>Bit <c>i</c> is the XOR of bits 0 to <c>i</c>.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static ulong PrefixXor(ulong bits)
		{
			bits ^= bits << 1;
			bits ^= bits << 2;
			bits ^= bits << 4;
			bits ^= bits << 8;
			bits ^= bits << 16;
			bits ^= bits << 32;
			return bits;
		}

		// Units escaped by a backslash: the unit after each odd-numbered backslash of a run
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private ulong NextEscaped(ulong backslash)
		{
			if (backslash == 0)
			{
				var carried = _nextIsEscaped;
				_nextIsEscaped = 0;
				return carried;
			}

			// A backslash escaped by the previous block can't start an escape
			var potentialEscape = backslash & ~_nextIsEscaped;

			// Subtracting each run's start from the odd bits flips the bits that pair up from the run's start: the
			// result marks the escaping backslashes and the units they escape
			var maybeEscaped = potentialEscape << 1;
			var escapeAndEscaped = ((maybeEscaped | OddBits) - potentialEscape) ^ OddBits;

			var escaped = escapeAndEscaped ^ (backslash | _nextIsEscaped);
			var escape = escapeAndEscaped & backslash;
			_nextIsEscaped = escape >> 63;

			return escaped;
		}
	}
}
