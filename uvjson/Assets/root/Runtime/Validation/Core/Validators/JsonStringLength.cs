using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Unity.Burst.CompilerServices;
using Unity.Burst.Intrinsics;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Validation.Core.Validators
{
	/// <summary>
	/// The length limits of a string node, shared by <see cref="SchemaValidator{TUnits}"/> and
	/// <see cref="TwoStageSchemaValidator{TUnits,TSource}"/>.
	/// </summary>
	internal static unsafe class JsonStringLength<TUnits> where TUnits : struct, ICodeUnits
	{
		private const JsonValidationOptions UnitOptions =
			JsonValidationOptions.StringLengthInCodePoints | JsonValidationOptions.StringLengthInInputUnits;

		// The most input units one counted unit can take: an escape (\uXXXX), or a pair of them for one code point
		private const uint UnitsPerEscape = 6;
		private const uint UnitsPerEscapedPair = 12;

		// Shorter strings count faster by chunks on ARM, where a mask is slow to get out of a vector register
		private const int NeonMinimumUnits = 16;

		private const uint OddBits = 0xAAAA_AAAA;

		/// <summary>The options name at most one way to count.</summary>
		public static bool AreOptionsValid(JsonValidationOptions options) => (options & UnitOptions) != UnitOptions;

		/// <summary>
		/// The string from its opening quote at <paramref name="start"/> to <paramref name="end"/> (after its closing
		/// quote) is as long as <paramref name="node"/> allows; or false after writing the error. The string must
		/// already be validated.
		/// </summary>
		/// <remarks>
		/// Not inlined: strings without limits shouldn't pay for it in the callers' registers. The counting is a function
		/// of its own with the same parameters, so that it's a tail call and the strings that need none save no registers.
		/// </remarks>
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static bool IsWithinLimits(byte* data, int start, int end, in RuntimeJsonSchemaNode node,
			JsonValidationOptions options, JsonOperationResult* result)
		{
			var min = node.HasMinLength ? node.MinLength : 0u;
			var max = node.HasMaxLength ? node.MaxLength : uint.MaxValue;
			var length = (uint)(end - start - 2);

			// The most input units one counted unit can take
			var widest = (options & JsonValidationOptions.StringLengthInInputUnits) != 0 ? 1u
				: (options & JsonValidationOptions.StringLengthInCodePoints) != 0 ? UnitsPerEscapedPair
				: UnitsPerEscape;

			// No string counts more than its input units, or less than a fixed share of them: most need no count
			if (length <= max && length >= (ulong)min * widest)
				return true;

			return IsCountWithinLimits(data, start, end, node, options, result);
		}

		/// <summary><see cref="IsWithinLimits"/> by the exact length.</summary>
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static bool IsCountWithinLimits(byte* data, int start, int end, in RuntimeJsonSchemaNode node,
			JsonValidationOptions options, JsonOperationResult* result)
		{
			var min = node.HasMinLength ? node.MinLength : 0u;
			var max = node.HasMaxLength ? node.MaxLength : uint.MaxValue;
			var length = end - start - 2;

			if ((options & JsonValidationOptions.StringLengthInInputUnits) == 0)
				length = Count(data, start + 1, end - 1, (options & JsonValidationOptions.StringLengthInCodePoints) != 0);

			if ((uint)length >= min && (uint)length <= max)
				return true;

			JsonOperationResult.StringLengthOutOfRange(start, length, (uint)length < min ? min : max, out *result);
			return false;
		}

		/// <summary>UTF-16 units or code points of the valid string content in [index, end), escapes decoded.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int Count(byte* data, int index, int end, bool inCodePoints)
		{
			if (index >= end)
				return 0;

			// The last window is loaded so that it ends with the string: only the first few units of an input lack room
			var useWindows = X86.Sse2.IsSse2Supported || (Arm.Neon.IsNeonSupported && end - index > NeonMinimumUnits);

			return useWindows && end >= StringLengthClassifier.WindowUnits
				? CountWindows(data, index, end, inCodePoints)
				: CountChunks(data, index, end, inCodePoints);
		}

		/// <summary><see cref="Count"/> by SIMD windows, without a branch on the content. Needs
		/// <paramref name="end"/> to be at least <see cref="StringLengthClassifier.WindowUnits"/>.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int CountWindows(byte* data, int index, int end, bool inCodePoints)
		{
			var units = default(TUnits);
			var length = end - index;
			var lastWindow = end - StringLengthClassifier.WindowUnits;
			var supplementary = inCodePoints ? 0u : ~0u;
			var isFirstEscaped = 0u;

			do
			{
				var window = math.min(index, lastWindow);
				units.ClassifyLength(data, window, inCodePoints, out var masks);

				// Units before the index: already counted, or before the string
				var skipped = index - window;
				var backslash = masks.Backslash >> skipped;

				// The backslashes that start an escape and the units they escape, as in JsonStructuralScanner
				var potentialEscape = backslash & ~isFirstEscaped;
				var escapeAndEscaped = (((potentialEscape << 1) | OddBits) - potentialEscape) ^ OddBits;
				var escaped = escapeAndEscaped ^ (backslash | isFirstEscaped);
				var escape = escapeAndEscaped & backslash;
				isFirstEscaped = escape >> 31;

				// An escape counts as the unit after its backslash; of \uXXXX, the digits don't count either
				var unicode = escaped & (masks.LetterU >> skipped);

				length -= math.countbits((masks.Uncounted >> skipped) | escape);
				length += math.countbits((masks.Supplementary >> skipped) & supplementary);
				length -= math.countbits(unicode) * 4;

				if (inCodePoints)
					length -= LowSurrogateEscapes(data, index, unicode);

				index += StringLengthClassifier.WindowUnits;
			}
			while (index < end);

			return length;
		}

		/// <summary>How many of the <c>\uXXXX</c> escapes, given by the bits of their 'u', are low surrogates.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int LowSurrogateEscapes(byte* data, int index, uint unicode)
		{
			var count = 0;

			for (; unicode != 0; unicode &= unicode - 1)
				count += IsLowSurrogateEscape(data, index + math.tzcnt(unicode)) ? 1 : 0;

			return count;
		}

		/// <summary><see cref="Count"/> by 8-byte chunks: without SSE2 or NEON, and at the start of an input.</summary>
		/// <remarks>Not inlined: rare where the windows run.</remarks>
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static int CountChunks(byte* data, int index, int end, bool inCodePoints)
		{
			var units = default(TUnits);
			var lanes = units.UnitsPerChunk;
			var length = end - index;
			var isFirstEscaped = false;

			do
			{
				length -= Uncounted(data, LoadChunk(data, index, end), index, inCodePoints, ref isFirstEscaped);
				index += lanes;
			}
			while (index < end);

			return length;
		}

		/// <summary>The chunk at <paramref name="index"/>, with zero lanes from <paramref name="end"/> on.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong LoadChunk(byte* data, int index, int end)
		{
			var units = default(TUnits);
			var lanes = units.UnitsPerChunk;
			var laneBits = 64 / lanes;

			if (Hint.Likely(end >= lanes))
			{
				// Loaded so that it ends with the string, then without the units before the index
				var first = math.min(index, end - lanes);
				return units.LoadChunk(data, first) >> ((index - first) * laneBits);
			}

			var chunk = 0ul;

			// A fixed count: over the string's own length Burst builds a vector loop, whose registers cost every call
			for (var lane = 0; lane < lanes; lane++)
			{
				if (index + lane < end)
					chunk |= (ulong)units.Load(data, index + lane) << (lane * laneBits);
			}

			return chunk;
		}

		/// <summary>
		/// The units of <paramref name="chunk"/>, loaded from <paramref name="index"/>, that don't count, escapes that
		/// start in it included.
		/// </summary>
		/// <param name="isFirstEscaped">The chunk's first unit is escaped by the one before; set for the next chunk.</param>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int Uncounted(byte* data, ulong chunk, int index, bool inCodePoints, ref bool isFirstEscaped)
		{
			var units = default(TUnits);
			var uncounted = units.UncountedUnits(chunk, inCodePoints);
			var backslashes = units.BackslashMask(chunk);

			if (isFirstEscaped)
			{
				// The lane holds the backslash of a '\\' escape that starts in the chunk before
				backslashes &= backslashes - 1;
				isFirstEscaped = false;
			}

			while (backslashes != 0)
			{
				var lane = units.LowestLane(backslashes);
				backslashes &= backslashes - 1;

				var escaped = units.Load(data, index + lane + 1);

				if (escaped == '\\')
				{
					// The escaped backslash is the next lane, or the next chunk's first
					if (lane == units.UnitsPerChunk - 1)
						isFirstEscaped = true;
					else
						backslashes &= backslashes - 1;
				}

				uncounted += escaped != 'u' ? 1 : UncountedInUnicodeEscape(data, index + lane, inCodePoints);
			}

			return uncounted;
		}

		// \uXXXX is one unit of six. With code points, the low half of a surrogate pair is none
		private static int UncountedInUnicodeEscape(byte* data, int index, bool inCodePoints) =>
			(int)(inCodePoints && IsLowSurrogateEscape(data, index + 1) ? UnitsPerEscape : UnitsPerEscape - 1);

		/// <summary>The digits after the 'u' at <paramref name="index"/> are DC00 to DFFF.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool IsLowSurrogateEscape(byte* data, int index)
		{
			var units = default(TUnits);

			return (units.Load(data, index + 1) | 0x20) == 'd' &&
			       (uint)((units.Load(data, index + 2) | 0x20) - 'c') <= 'f' - 'c';
		}
	}
}
