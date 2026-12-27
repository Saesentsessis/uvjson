using Saesentsessis.Json.Schema.Results;
using Unity.Burst.Intrinsics;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Validation.Core.Characters
{
	/// <summary>
	/// Everything the generic validators need to know about the input encoding. Implemented by empty structs and
	/// called on <c>default(T)</c>, so Burst specialises and inlines each call per encoding.
	/// </summary>
	/// <remarks>
	/// Indices and lengths are in code units (bytes for UTF-8, chars for UTF-16); <c>data</c> is the start of the
	/// input as a byte pointer. This is the per-character interim boundary: the two-stage design replaces most of it
	/// with a block classifier (see .claude/CLAUDE.md, "Burst function API").
	/// </remarks>
	internal unsafe interface ICodeUnits
	{
		/// <summary>Code units in one 8-byte chunk: 8 for UTF-8, 4 for UTF-16.</summary>
		int UnitsPerChunk { get; }

		/// <summary>Bytes per code unit: 1 for UTF-8, 2 for UTF-16.</summary>
		int BytesPerUnit { get; }

		/// <summary>Writes <paramref name="count"/> spaces from unit <paramref name="index"/> on.</summary>
		void FillSpaces(byte* data, int index, int count);

		/// <summary>
		/// Stage 1: the <see cref="JsonCharacterMasks"/> of the <see cref="JsonBlockReader{TUnits}.BlockUnits"/> units
		/// at <paramref name="block"/>.
		/// </summary>
		void Classify(byte* block, out JsonCharacterMasks masks);

		/// <summary>
		/// Stage 1: the units of the block where an ill-formed character is detected (UTF-8: <see cref="Utf8Validator"/>;
		/// UTF-16: an unpaired surrogate), from its <paramref name="masks"/>, carrying <paramref name="state"/> to the
		/// next block. A superset where the check isn't vectorised.
		/// </summary>
		ulong UnicodeErrors(byte* block, in JsonCharacterMasks masks, ref JsonUnicodeState state);

		/// <summary>Stage 1: the escape character classes of the block (<see cref="EscapeClassifier"/>).</summary>
		void ClassifyEscapes(byte* block, out JsonEscapeMasks masks);

		/// <summary>The code unit at <paramref name="index"/>.</summary>
		int Load(byte* data, int index);

		/// <summary>
		/// SWAR mask with the top bit of every lane, among the <see cref="UnitsPerChunk"/> units at
		/// <paramref name="index"/>, where a string scan must stop (<see cref="IsStringStop"/>). Only the lowest set lane
		/// is exact.
		/// </summary>
		ulong StringStopMask(byte* data, int index);

		/// <summary>
		/// A unit a string scan must stop at: '"', '\', a control character (below U+0020), or the start of a
		/// multi-unit character (UTF-8: a byte of 0x80 and up; UTF-16: a surrogate).
		/// </summary>
		bool IsStringStop(int unit);

		/// <summary>
		/// Validates the multi-unit characters from <paramref name="index"/> on (the unit there is one) up to the next
		/// single-unit character, and returns its index; or -1 after writing the error. UTF-8: well-formed sequences
		/// (RFC 3629, no overlongs, no encoded surrogates, nothing above U+10FFFF). UTF-16: surrogate pairs.
		/// </summary>
		int SkipMultiUnit(byte* data, int length, int index, JsonOperationResult* result);

		/// <summary>
		/// <see cref="StringLengthClassifier"/> over its <see cref="StringLengthClassifier.WindowUnits"/> units at
		/// <paramref name="index"/>, all readable. x86 only.
		/// </summary>
		void ClassifyLength(byte* data, int index, bool inCodePoints, out JsonLengthMasks masks);

		/// <summary>The <see cref="UnitsPerChunk"/> units at <paramref name="index"/>, the first in the lowest lane.</summary>
		ulong LoadChunk(byte* data, int index);

		/// <summary>Mask with the top bit of exactly the lanes of <paramref name="chunk"/> that hold '\'.</summary>
		ulong BackslashMask(ulong chunk);

		/// <summary>
		/// How many more units than characters of a string's length <paramref name="chunk"/> holds, for well-formed text
		/// and escapes aside: characters are code points or, with <paramref name="inCodePoints"/> false, UTF-16 units.
		/// Zero lanes add nothing.
		/// </summary>
		int UncountedUnits(ulong chunk, bool inCodePoints);

		/// <summary>Units of a byte-order mark at the start of the input (UTF-8 EF BB BF, UTF-16 U+FEFF), or 0.</summary>
		int ByteOrderMarkUnits(byte* data, int length);

		/// <summary>The top bit of each lane that is no digit, exact up to the lowest one.</summary>
		ulong NonDigitLanes(ulong chunk);

		/// <summary>Code-unit offset of the lowest lane set in a non-zero <see cref="StringStopMask"/>.</summary>
		int LowestLane(ulong mask);

		/// <summary>The 4 units at <paramref name="index"/> are "null". Needs 4 readable units.</summary>
		bool IsNull(byte* data, int index);

		/// <summary>The 4 units at <paramref name="index"/> are "true". Needs 4 readable units.</summary>
		bool IsTrue(byte* data, int index);

		/// <summary>The 4 units at <paramref name="index"/> are "fals". Needs 4 readable units.</summary>
		bool IsFals(byte* data, int index);

		/// <summary>
		/// The <paramref name="length"/> (at least 1) units at <paramref name="index"/> are the ASCII text at
		/// <paramref name="key"/>. Reads only the <paramref name="remaining"/> units of the input from
		/// <paramref name="index"/> on, but up to <see cref="Runtime.NativeJsonSchema.KeyPaddingBytes"/> bytes at the
		/// key, whatever its length.
		/// </summary>
		bool KeyEquals(byte* data, int index, int remaining, byte* key, int length);

		/// <summary>
		/// <see cref="DigitClassifier"/>: the digits among the <see cref="DigitClassifier.WindowUnits"/> units at
		/// <paramref name="index"/>, all readable. x86 only (0 elsewhere).
		/// </summary>
		uint DigitMask(byte* data, int index);

		/// <summary>
		/// The 8 units at <paramref name="index"/> (all readable) as bytes, the first in the lowest. A unit above U+007F
		/// becomes some byte that is no ASCII character of JSON's syntax, a digit or a letter.
		/// </summary>
		ulong LoadNarrow(byte* data, int index);

		/// <summary>The same for 16 units. x86 only (0 elsewhere).</summary>
		v128 LoadNarrow16(byte* data, int index);

		/// <summary>
		/// How many of the 16 units at <paramref name="index"/> (all readable) come before the first quote; 16 without one.
		/// </summary>
		int UnitsBeforeQuote(byte* data, int index);

		/// <summary><see cref="Utils.Int64Parser"/>.GetNumberLength over the units at <paramref name="index"/>.</summary>
		int GetNumberLength(byte* data, int index, int remaining, bool negative);

		/// <summary><see cref="Utils.Int64Parser"/>.ParseDigits over the units at <paramref name="index"/>.</summary>
		long ParseDigits(byte* data, int index, int length);

		/// <summary><see cref="Utils.NumberParsingUtils"/>.ParseDecimalNumber in this encoding.</summary>
		bool ParseDecimalNumber(byte* data, int length, ref int index, ref JsonOperationResult result,
			out RangeInt integerRange, out RangeInt fractionRange, out RangeInt exponentRange);

		/// <summary><see cref="Utils.NumberParsingUtils"/>.ParseFloat64 in this encoding.</summary>
		double ParseFloat64(byte* data, RangeInt integerRange, RangeInt fractionRange, RangeInt exponentRange);
	}
}
