using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Burst.Intrinsics;
using Unity.Mathematics;
using UnityEngine;
using static Unity.Burst.Intrinsics.X86.Sse2;

namespace Saesentsessis.Json.Schema.Validation.Core.Characters
{
	/// <summary>UTF-8 input: one byte per code unit.</summary>
	internal unsafe struct Utf8CodeUnits : ICodeUnits
	{
		// Eight '"' (0x22) and eight '\' (0x5C) lanes
		private const ulong QuoteLanes = 0x2222_2222_2222_2222;
		private const ulong BackslashLanes = 0x5C5C_5C5C_5C5C_5C5C;

		// SWAR zero-lane detection constants for 8-bit lanes
		private const ulong LowBits = 0x0101_0101_0101_0101;
		private const ulong HighBits = 0x8080_8080_8080_8080;

		// Eight 0x20 lanes: a lane below it is a control character
		private const ulong SpaceLanes = 0x2020_2020_2020_2020;

		// "null", "true" and "fals" as little-endian uints
		private const uint NullMagic = 0x6C6C_756E;
		private const uint TrueMagic = 0x6575_7274;
		private const uint FalsMagic = 0x736C_6166;

		public int UnitsPerChunk
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => 8;
		}

		public int BytesPerUnit
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => 1;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void FillSpaces(byte* data, int index, int count) => UnsafeUtility.MemSet(data + index, (byte)' ', count);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void Classify(byte* block, out JsonCharacterMasks masks) => Utf8CharacterClassifier.Classify(block, out masks);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public ulong UnicodeErrors(byte* block, in JsonCharacterMasks masks, ref JsonUnicodeState state) =>
			Utf8Validator.Errors(block, masks.Unicode, ref state);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void ClassifyEscapes(byte* block, out JsonEscapeMasks masks) => EscapeClassifier.ClassifyUtf8(block, out masks);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int Load(byte* data, int index) => data[index];

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public ulong StringStopMask(byte* data, int index)
		{
			var chunk = MemoryUtils.Load64(data + index);
			var quote = chunk ^ QuoteLanes;
			var backslash = chunk ^ BackslashLanes;

			// Zero lanes of quote and backslash; lanes below 0x20 (they borrow); lanes of 0x80 and up (top bit set)
			return ((quote - LowBits) & ~quote | (backslash - LowBits) & ~backslash |
			        (chunk - SpaceLanes) & ~chunk | chunk) & HighBits;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool IsStringStop(int unit) => unit == '"' || unit == '\\' || (uint)(unit - 0x20) >= 0x60u;

		public int SkipMultiUnit(byte* data, int length, int index, JsonOperationResult* result)
		{
			do
			{
				var lead = (int)data[index];

				if (lead < 0x80)
					return index;

				// The continuation count, and the allowed range of the second byte (RFC 3629, table 3-7)
				int continuations;
				var low = 0x80;
				var high = 0xBF;

				if ((uint)(lead - 0xC2) <= 0xDF - 0xC2)
					continuations = 1;
				else if (lead == 0xE0)
				{
					continuations = 2;
					low = 0xA0;
				}
				else if (lead == 0xED)
				{
					// Not U+D800 to U+DFFF
					continuations = 2;
					high = 0x9F;
				}
				else if ((uint)(lead - 0xE1) <= 0xEF - 0xE1)
					continuations = 2;
				else if (lead == 0xF0)
				{
					continuations = 3;
					low = 0x90;
				}
				else if (lead == 0xF4)
				{
					// Not above U+10FFFF
					continuations = 3;
					high = 0x8F;
				}
				else if ((uint)(lead - 0xF1) <= 0xF3 - 0xF1)
					continuations = 3;
				else
				{
					// A continuation byte without a lead, an overlong lead (C0, C1) or F5 and up
					JsonOperationResult.InvalidUtf8Sequence(index, lead, out *result);
					return -1;
				}

				for (var k = 1; k <= continuations; k++)
				{
					if (index + k >= length)
					{
						JsonOperationResult.UnexpectedEndWhileParsingString(length, out *result);
						return -1;
					}

					var b = (int)data[index + k];

					if ((uint)(b - low) > (uint)(high - low))
					{
						JsonOperationResult.InvalidUtf8Sequence(index, lead, out *result);
						return -1;
					}

					low = 0x80;
					high = 0xBF;
				}

				index += continuations + 1;
			}
			while (index < length);

			return index;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void ClassifyLength(byte* data, int index, bool inCodePoints, out JsonLengthMasks masks) =>
			StringLengthClassifier.Utf8(data + index, out masks);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public ulong LoadChunk(byte* data, int index) => MemoryUtils.Load64(data + index);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public ulong BackslashMask(ulong chunk)
		{
			// Exact zero lanes: no borrow or carry leaves a lane
			var lanes = chunk ^ BackslashLanes;
			return ~(((lanes & ~HighBits) + ~HighBits) | lanes) & HighBits;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int UncountedUnits(ulong chunk, bool inCodePoints)
		{
			// Continuation bytes (10xxxxxx) don't count. A 4-byte lead (11110xxx) is two UTF-16 units
			var uncounted = math.countbits(chunk & ~(chunk << 1) & HighBits);

			return inCodePoints
				? uncounted
				: uncounted - math.countbits(chunk & (chunk << 1) & (chunk << 2) & (chunk << 3) & HighBits);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int ByteOrderMarkUnits(byte* data, int length) =>
			length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? 3 : 0;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public ulong NonDigitLanes(ulong chunk) => Int64Parser.NonDigitMaskUtf8(chunk);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int LowestLane(ulong mask) => math.tzcnt(mask) >> 3;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool IsNull(byte* data, int index) => MemoryUtils.Load32(data + index) == NullMagic;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool IsTrue(byte* data, int index) => MemoryUtils.Load32(data + index) == TrueMagic;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool IsFals(byte* data, int index) => MemoryUtils.Load32(data + index) == FalsMagic;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool KeyEquals(byte* data, int index, int remaining, byte* key, int length)
		{
			var units = data + index;

			// Nearly every key: one load of the text (padded, so it can't leave the key block) and its units
			if (IsSse2Supported && length <= 16 && remaining >= 16)
			{
				var equal = cmpeq_epi8(MemoryUtils.Load128(units), MemoryUtils.Load128(key));
				var differ = ~movemask_epi8(equal);

				return differ << (32 - length) == 0;
			}

			// The last load overlaps the one before it instead of reading past the end
			if (length >= 8)
			{
				for (var i = 0; i < length - 8; i += 8)
				{
					if (MemoryUtils.Load64(units + i) != MemoryUtils.Load64(key + i))
						return false;
				}

				return MemoryUtils.Load64(units + length - 8) == MemoryUtils.Load64(key + length - 8);
			}

			if (length >= 4)
				return ((MemoryUtils.Load32(units) ^ MemoryUtils.Load32(key)) |
				        (MemoryUtils.Load32(units + length - 4) ^ MemoryUtils.Load32(key + length - 4))) == 0;

			// First, middle and last cover 1 to 3
			var middle = length >> 1;

			return ((units[0] ^ key[0]) | (units[middle] ^ key[middle]) | (units[length - 1] ^ key[length - 1])) == 0;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public uint DigitMask(byte* data, int index) => DigitClassifier.Utf8(data + index);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public ulong LoadNarrow(byte* data, int index) => MemoryUtils.Load64(data + index);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public v128 LoadNarrow16(byte* data, int index)
		{
			if (X86.Sse2.IsSse2Supported)
				return X86.Sse2.loadu_si128(data + index);

			return default;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int UnitsBeforeQuote(byte* data, int index)
		{
			if (X86.Sse2.IsSse2Supported)
				return math.tzcnt(X86.Sse2.movemask_epi8(X86.Sse2.cmpeq_epi8(MemoryUtils.Load128(data + index),
					X86.Sse2.set1_epi8((sbyte)'"'))) | 1 << 16);

			// Also on ARM: a NEON comparison and getting its mask out was up to 10% slower on wide objects (A78)
			return NarrowText.UnitsBeforeQuote(LoadNarrow(data, index), LoadNarrow(data, index + 8));
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int GetNumberLength(byte* data, int index, int remaining, bool negative)
			=> Int64Parser.GetNumberLength(data + index, remaining, negative);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public long ParseDigits(byte* data, int index, int length) => Int64Parser.ParseDigits(data + index, length);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool ParseDecimalNumber(byte* data, int length, ref int index, ref JsonOperationResult result,
			out RangeInt integerRange, out RangeInt fractionRange, out RangeInt exponentRange)
			=> NumberParsingUtils.ParseDecimalNumber(data, length, ref index, ref result, out integerRange,
				out fractionRange, out exponentRange);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public double ParseFloat64(byte* data, RangeInt integerRange, RangeInt fractionRange, RangeInt exponentRange)
			=> NumberParsingUtils.ParseFloat64(data, integerRange, fractionRange, exponentRange);
	}
}
