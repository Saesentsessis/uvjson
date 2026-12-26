using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Validation.Core.Validators;
using Unity.Burst.CompilerServices;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Validation.Core.Characters
{
	/// <summary>
	/// Searches for single characters outside of stage 1, 16 or 8 units at a time and one at a time only next to an end of the
	/// input. Nothing outside of the input is read.
	/// </summary>
	internal static unsafe class JsonTextSearch<TUnits> where TUnits : struct, ICodeUnits
	{
		private const int WindowUnits = 16;
		private const int ChunkUnits = 8;

		/// <summary>The closing quote of a valid string, from its first unit after the opening one.</summary>
		public static int EndOfText(byte* data, int length, int start)
		{
			var units = default(TUnits);
			var index = start;

			while (length - index >= WindowUnits)
			{
				var count = units.UnitsBeforeQuote(data, index);
				index += count;

				if (count == WindowUnits)
					continue;

				if (Hint.Likely(IsEscaped(data, start, index) == false))
					return index;

				index++;
			}

			while (units.Load(data, index) != '"' || IsEscaped(data, start, index))
				index++;

			return index;
		}

		// An odd number of backslashes before the unit
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool IsEscaped(byte* data, int start, int index)
		{
			var first = index;

			while (first > start && default(TUnits).Load(data, first - 1) == '\\')
				first--;

			return ((index - first) & 1) != 0;
		}

		/// <summary>The index after the last quote before <paramref name="end"/>. There has to be one.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int AfterQuoteBefore(byte* data, int end)
		{
			// Nearly always the unit before
			return default(TUnits).Load(data, end - 1) == '"' ? end : SearchQuoteBackwards(data, end - 1);
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static int SearchQuoteBackwards(byte* data, int end)
		{
			for (; end >= ChunkUnits; end -= ChunkUnits)
			{
				var quotes = NarrowText.BytesEqualTo(default(TUnits).LoadNarrow(data, end - ChunkUnits), (byte)'"');

				if (quotes != 0)
					return end - (math.lzcnt(quotes) >> 3);
			}

			while (default(TUnits).Load(data, end - 1) != '"')
				end--;

			return end;
		}

		/// <summary>The first unit from <paramref name="index"/> on that is no whitespace, or the length.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int SkipWhitespaces(byte* data, int length, int index)
		{
			// Compact text has none, or one space
			if (index >= length || JsonScanner<TUnits>.IsWhitespace(default(TUnits).Load(data, index)) == false)
				return index;

			index++;

			if (index >= length || JsonScanner<TUnits>.IsWhitespace(default(TUnits).Load(data, index)) == false)
				return index;

			return SkipIndentation(data, length, index + 1);
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static int SkipIndentation(byte* data, int length, int index)
		{
			for (; length - index >= ChunkUnits; index += ChunkUnits)
			{
				var others = NarrowText.NotWhitespaceBytes(default(TUnits).LoadNarrow(data, index));

				if (others != 0)
					return index + (math.tzcnt(others) >> 3);
			}

			while (index < length && JsonScanner<TUnits>.IsWhitespace(default(TUnits).Load(data, index)))
				index++;

			return index;
		}

		/// <summary>How many lines end before <paramref name="end"/>, and where the one it is in starts.</summary>
		public static int CountLineEnds(byte* data, int end, out int lineStart)
		{
			var count = 0;
			var index = 0;

			lineStart = 0;

			for (; end - index >= ChunkUnits; index += ChunkUnits)
			{
				var lineEnds = NarrowText.BytesEqualTo(default(TUnits).LoadNarrow(data, index), (byte)'\n');

				if (lineEnds == 0)
					continue;

				count += math.countbits(lineEnds);
				lineStart = index + ChunkUnits - (math.lzcnt(lineEnds) >> 3);
			}

			for (; index < end; index++)
			{
				if (default(TUnits).Load(data, index) != '\n')
					continue;

				count++;
				lineStart = index + 1;
			}

			return count;
		}
	}
}
