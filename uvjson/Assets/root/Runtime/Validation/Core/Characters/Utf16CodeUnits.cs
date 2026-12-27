using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using Unity.Burst.Intrinsics;
using Unity.Mathematics;
using UnityEngine;
using static Unity.Burst.Intrinsics.X86.Sse2;

namespace Saesentsessis.Json.Schema.Validation.Core.Characters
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

		// The low surrogate test: unit & 0xFC00 == 0xDC00
		private const ulong LowSurrogateMaskLanes = 0xFC00_FC00_FC00_FC00;
		private const ulong LowSurrogateLanes = 0xDC00_DC00_DC00_DC00;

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
		public void ClassifyLength(byte* data, int index, bool inCodePoints, out JsonLengthMasks masks) =>
			StringLengthClassifier.Utf16((ushort*)data + index, inCodePoints, out masks);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public ulong LoadChunk(byte* data, int index) => MemoryUtils.Load64((ushort*)data + index);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public ulong BackslashMask(ulong chunk) => ZeroLanes(chunk ^ BackslashLanes);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int UncountedUnits(ulong chunk, bool inCodePoints)
		{
			// A pair is one code point: its low surrogate (DC00 to DFFF) doesn't count
			return inCodePoints ? math.countbits(ZeroLanes((chunk & LowSurrogateMaskLanes) ^ LowSurrogateLanes)) : 0;
		}

		// Exact zero lanes: no borrow or carry leaves a lane
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong ZeroLanes(ulong lanes) => ~(((lanes & ~HighBits) + ~HighBits) | lanes) & HighBits;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int ByteOrderMarkUnits(byte* data, int length) => length >= 1 && ((ushort*)data)[0] == 0xFEFF ? 1 : 0;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public ulong NonDigitLanes(ulong chunk) => Int64Parser.NonDigitMaskUtf16(chunk);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int LowestLane(ulong mask) => math.tzcnt(mask) >> 4;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool IsNull(byte* data, int index) => MemoryUtils.Load64((ushort*)data + index) == NullMagic;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool IsTrue(byte* data, int index) => MemoryUtils.Load64((ushort*)data + index) == TrueMagic;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool IsFals(byte* data, int index) => MemoryUtils.Load64((ushort*)data + index) == FalsMagic;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool KeyEquals(byte* data, int index, int remaining, byte* key, int length)
		{
			var units = (ushort*)data + index;

			// Nearly every key: one load of the text (padded, so it can't leave the key block) and its units
			if (IsSse2Supported && length <= 16 && remaining >= 16)
			{
				var text = MemoryUtils.Load128(key);
				var low = cmpeq_epi16(MemoryUtils.Load128(units), unpacklo_epi8(text, setzero_si128()));
				var high = cmpeq_epi16(MemoryUtils.Load128(units + 8), unpackhi_epi8(text, setzero_si128()));
				var equal = packs_epi16(low, high);
				var differ = ~movemask_epi8(equal);

				return differ << (32 - length) == 0;
			}

			// The last load overlaps the one before it instead of reading past the end
			if (length >= 4)
			{
				for (var i = 0; i < length - 4; i += 4)
				{
					if (MemoryUtils.Load64(units + i) != Widen(MemoryUtils.Load32(key + i)))
						return false;
				}

				return MemoryUtils.Load64(units + length - 4) == Widen(MemoryUtils.Load32(key + length - 4));
			}

			// First, middle and last cover 1 to 3
			var middle = length >> 1;

			return ((units[0] ^ key[0]) | (units[middle] ^ key[middle]) | (units[length - 1] ^ key[length - 1])) == 0;
		}

		// Four bytes to four 16-bit lanes
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong Widen(uint bytes)
		{
			var lanes = (ulong)bytes;
			lanes = (lanes | (lanes << 16)) & 0x0000_FFFF_0000_FFFF;

			return (lanes | (lanes << 8)) & 0x00FF_00FF_00FF_00FF;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public uint DigitMask(byte* data, int index) => DigitClassifier.Utf16((ushort*)data + index);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public ulong LoadNarrow(byte* data, int index)
		{
			var units = (ushort*)data + index;

			// Signed saturation: 0x100 to 0x7FFF become 0xFF, and from 0x8000 on 0x00
			if (X86.Sse2.IsSse2Supported)
				return X86.Sse2.packus_epi16(MemoryUtils.Load128((byte*)units), default).ULong0;

			if (Arm.Neon.IsNeonSupported)
				return Arm.Neon.vqmovn_u16(Arm.Neon.vld1q_u16(units)).ULong0;

			return Narrow(MemoryUtils.Load64((byte*)units)) | Narrow(MemoryUtils.Load64((byte*)(units + 4))) << 32;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public v128 LoadNarrow16(byte* data, int index)
		{
			var units = (ushort*)data + index;

			if (X86.Sse2.IsSse2Supported)
				return X86.Sse2.packus_epi16(X86.Sse2.loadu_si128(units), X86.Sse2.loadu_si128(units + 8));

			return default;
		}

		// 4 units into the low 4 bytes, one with a high byte set to 0x80 or more
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong Narrow(ulong units)
		{
			const ulong low = 0x00FF_00FF_00FF_00FFul;

			var wide = ((((units >> 8) & low) + low) >> 1) & 0x0080_0080_0080_0080ul;
			var bytes = (units & low) | wide;

			bytes = (bytes | bytes >> 8) & 0x0000_FFFF_0000_FFFFul;
			return (bytes | bytes >> 16) & 0xFFFF_FFFFul;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int UnitsBeforeQuote(byte* data, int index)
		{
			var units = (ushort*)data + index;

			if (X86.Sse2.IsSse2Supported)
			{
				var quote = X86.Sse2.set1_epi16((short)'"');
				var lanes = X86.Sse2.packs_epi16(X86.Sse2.cmpeq_epi16(MemoryUtils.Load128((byte*)units), quote),
					X86.Sse2.cmpeq_epi16(MemoryUtils.Load128((byte*)(units + 8)), quote));

				return math.tzcnt(X86.Sse2.movemask_epi8(lanes) | 1 << 16);
			}

			if (Arm.Neon.IsNeonSupported)
			{
				var quote = Arm.Neon.vdupq_n_u16('"');

				return NeonMasks.FirstSet(Arm.Neon.vcombine_u8(
					Arm.Neon.vmovn_u16(Arm.Neon.vceqq_u16(Arm.Neon.vld1q_u16(units), quote)),
					Arm.Neon.vmovn_u16(Arm.Neon.vceqq_u16(Arm.Neon.vld1q_u16(units + 8), quote))));
			}

			return NarrowText.UnitsBeforeQuote(LoadNarrow(data, index), LoadNarrow(data, index + 8));
		}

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
