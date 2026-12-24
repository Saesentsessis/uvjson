using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Utils;
using Unity.Mathematics;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Validation.Core
{
	/// <summary>UTF-16 input: two bytes per code unit, little-endian.</summary>
	internal unsafe struct Utf16CodeUnits : ICodeUnits
	{
		// Four '"' (0x0022) and four '\' (0x005C) lanes
		private const ulong QuoteLanes = 0x0022_0022_0022_0022;
		private const ulong BackslashLanes = 0x005C_005C_005C_005C;

		// SWAR zero-lane detection constants for 16-bit lanes
		private const ulong LowBits = 0x0001_0001_0001_0001;
		private const ulong HighBits = 0x8000_8000_8000_8000;

		// Four 0x0020 lanes (below it: a control character), and the surrogate test: unit & 0xF800 == 0xD800
		private const ulong SpaceLanes = 0x0020_0020_0020_0020;
		private const ulong SurrogateMaskLanes = 0xF800_F800_F800_F800;
		private const ulong SurrogateLanes = 0xD800_D800_D800_D800;

		// "null", "true" and "fals" as little-endian ulongs of four chars
		private const ulong NullMagic = 0x006C_006C_0075_006E;
		private const ulong TrueMagic = 0x0065_0075_0072_0074;
		private const ulong FalsMagic = 0x0073_006C_0061_0066;

		public int UnitsPerChunk
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => 4;
		}

		public int BytesPerUnit
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => 2;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void FillSpaces(byte* data, int index, int count)
		{
			var units = (ushort*)data + index;

			for (var i = 0; i < count; i++)
				units[i] = ' ';
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void Classify(byte* block, out JsonCharacterMasks masks) => Utf16CharacterClassifier.Classify(block, out masks);

		/// <remarks>
		/// Every low surrogate must follow a high one, so the high surrogates shifted by one unit (with the previous
		/// block's last unit carried in) equal the low ones; where they differ, a surrogate is unpaired: the unit after
		/// a lone high one, or a lone low one.
		/// </remarks>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public ulong UnicodeErrors(byte* block, in JsonCharacterMasks masks, ref JsonUnicodeState state)
		{
			var followsHigh = (masks.Unicode << 1) | state.CarryHigh;
			state.CarryHigh = masks.Unicode >> 63;

			return followsHigh ^ masks.UnicodeTrail;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void ClassifyEscapes(byte* block, out JsonEscapeMasks masks) => EscapeClassifier.ClassifyUtf16(block, out masks);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int Load(byte* data, int index) => ((ushort*)data)[index];

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public ulong StringStopMask(byte* data, int index)
		{
			var chunk = MemoryUtils.Load64((ushort*)data + index);
			var quote = chunk ^ QuoteLanes;
			var backslash = chunk ^ BackslashLanes;
			var surrogate = (chunk & SurrogateMaskLanes) ^ SurrogateLanes;

			// Zero lanes of quote, backslash and surrogate; lanes below 0x20 (they borrow; units of 0x8000 and up
			// have their top bit set, so ~chunk drops them)
			return ((quote - LowBits) & ~quote | (backslash - LowBits) & ~backslash |
			        (surrogate - LowBits) & ~surrogate | (chunk - SpaceLanes) & ~chunk) & HighBits;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool IsStringStop(int unit) =>
			unit == '"' || unit == '\\' || unit < 0x20 || (unit & 0xF800) == 0xD800;

		public int SkipMultiUnit(byte* data, int length, int index, JsonOperationResult* result)
		{
			var units = (ushort*)data;
			var unit = (int)units[index];

			// A high surrogate needs a low one right after it; a low one alone is unpaired
			if (unit < 0xDC00)
			{
				if (index + 1 >= length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingString(length, out *result);
					return -1;
				}

				if ((units[index + 1] & 0xFC00) == 0xDC00)
					return index + 2;
			}

			JsonOperationResult.LoneSurrogate(index, unit, out *result);
			return -1;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int ByteOrderMarkUnits(byte* data, int length) => length >= 1 && ((ushort*)data)[0] == 0xFEFF ? 1 : 0;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int LowestLane(ulong mask) => math.tzcnt(mask) >> 4;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool IsNull(byte* data, int index) => MemoryUtils.Load64((ushort*)data + index) == NullMagic;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool IsTrue(byte* data, int index) => MemoryUtils.Load64((ushort*)data + index) == TrueMagic;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool IsFals(byte* data, int index) => MemoryUtils.Load64((ushort*)data + index) == FalsMagic;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public uint DigitMask(byte* data, int index) => DigitClassifier.Utf16((ushort*)data + index);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int GetNumberLength(byte* data, int index, int remaining, bool negative)
			=> Int64Parser.GetNumberLength((ushort*)data + index, remaining, negative);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public long ParseDigits(byte* data, int index, int length)
			=> Int64Parser.ParseDigits((ushort*)data + index, length);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool ParseDecimalNumber(byte* data, int length, ref int index, ref JsonOperationResult result,
			out RangeInt integerRange, out RangeInt fractionRange, out RangeInt exponentRange)
			=> NumberParsingUtils.ParseDecimalNumber((char*)data, length, ref index, ref result, out integerRange,
				out fractionRange, out exponentRange);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public double ParseFloat64(byte* data, RangeInt integerRange, RangeInt fractionRange, RangeInt exponentRange)
			=> NumberParsingUtils.ParseFloat64((char*)data, integerRange, fractionRange, exponentRange);
	}
}
