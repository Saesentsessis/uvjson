using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Saesentsessis.Json.Schema.Validation.Core.Validators;
using Unity.Burst.CompilerServices;
using Unity.Burst.Intrinsics;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Validation.Core.Duplicates
{
	/// <summary>
	/// Adds keys and array elements to a <see cref="JsonSeenSet"/>, or reports them as duplicates. Everything here has been
	/// validated before. Equal means equal once deserialized: <c>1.0</c> and <c>1</c>, <c>"a"</c> and <c>"\u0061"</c>.
	/// </summary>
	internal static unsafe class JsonSeenValues<TUnits> where TUnits : struct, ICodeUnits
	{
		private const ulong HashSeed = 0x9FB2_1C65_1E98_DF25ul;
		private const ulong HashPrime = 0xD6E8_FEB8_6659_FD93ul;

		/// <summary>
		/// The key whose opening quote is at <paramref name="start"/> and that ends before <paramref name="end"/>. False after
		/// writing the error.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool AddKey(byte* data, int length, int start, int end, JsonSeenSet* set, JsonOperationResult* result)
		{
			var hash = HashText(data, length, start + 1, end - 1);

			if (ContainsText(data, length, start, hash, set))
			{
				JsonOperationResult.DuplicateObjectKey(start, out *result);
				return false;
			}

			return Add(hash, start, set, result);
		}

		/// <summary>
		/// <see cref="AddKey"/> for most keys: up to 16 units, none of them special, and not in the set. False, with nothing
		/// changed and no error written, for any other.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool TryAddPlainKey(byte* data, int length, int start, int end, JsonSeenSet* set)
		{
			return Hint.Likely(TryHashPlainText(data, length, start + 1, end - 1, out var hash)) && set->TryAddNew(hash, start);
		}

		/// <summary>
		/// Whether two keys are spelled the same, by their opening quotes. <paramref name="end"/> is the end of the second one,
		/// which has to be the later one.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool IsSameKey(byte* data, int length, int first, int second, int end)
		{
			var unitBytes = (long)default(TUnits).BytesPerUnit;
			var a = data + first * unitBytes;
			var b = data + second * unitBytes;

			// With the closing quote, so a longer key isn't the same
			var bytes = (end - second) * unitBytes;

			if (Hint.Unlikely((length - end) * unitBytes < 16))
				return UnsafeUtility.MemCmp(a, b, bytes) == 0;

			for (; Hint.Unlikely(bytes > 16); bytes -= 16, a += 16, b += 16)
			{
				if (StartsEqual(a, b, 16) == false)
					return false;
			}

			return StartsEqual(a, b, (int)bytes);
		}

		// The first 1 to 16 bytes. Reads 16
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool StartsEqual(byte* a, byte* b, int bytes)
		{
			if (X86.Sse2.IsSse2Supported)
			{
				var equal = X86.Sse2.movemask_epi8(X86.Sse2.cmpeq_epi8(X86.Sse2.loadu_si128(a), X86.Sse2.loadu_si128(b)));
				return (~equal & ((1 << bytes) - 1)) == 0;
			}

			var low = MemoryUtils.Load64(a) ^ MemoryUtils.Load64(b);
			var high = MemoryUtils.Load64(a + 8) ^ MemoryUtils.Load64(b + 8);

			// What is past the bytes is shifted out
			low <<= 64 - math.min(bytes, 8) * 8;
			high = math.select(high << (128 - bytes * 8), 0ul, bytes <= 8);
			return (low | high) == 0;
		}

		/// <summary>
		/// The element or field at <paramref name="start"/>, of the scalar type <paramref name="node"/>. False after writing the
		/// error. <paramref name="bits"/> is the set of an array whose elements have few possible values
		/// (<see cref="RuntimeJsonSchemaNode.HasFewValues"/>), or null. <paramref name="end"/> is only needed for a string.
		/// </summary>
		public static bool AddValue(byte* data, int length, int start, int end, RuntimeJsonSchemaNode* node, ulong* bits,
			JsonSeenSet* set, JsonOperationResult* result)
		{
			ulong value;
			bool isDuplicate;

			switch (node->Type)
			{
				case JsonSchemaType.String:
					value = HashText(data, length, start + 1, end - 1);
					isDuplicate = bits == null && ContainsText(data, length, start, value, set);
					break;
				case JsonSchemaType.Number:
					value = ReadNumber(data, length, start, node->IsLong, node->IsUnsigned);

					if (bits != null)
						value -= (ulong)node->MinLong;

					isDuplicate = bits == null && Contains(value, set);
					break;
				default:
					value = default(TUnits).Load(data, start) == 't' ? 1ul : 0ul;
					isDuplicate = bits == null && Contains(value, set);
					break;
			}

			if (bits != null)
			{
				isDuplicate = (*bits >> (int)value & 1) != 0;
				*bits |= 1ul << (int)value;
			}

			if (Hint.Unlikely(isDuplicate))
			{
				JsonOperationResult.DuplicateArrayElement(start, out *result);
				return false;
			}

			return bits != null || Add(value, start, set, result);
		}

		/// <summary>One past the string at <paramref name="start"/>, or <paramref name="start"/> if there is none.</summary>
		public static int EndOfString(byte* data, int length, int start)
		{
			return default(TUnits).Load(data, start) == '"'
				? JsonTextSearch<TUnits>.EndOfText(data, length, start + 1) + 1
				: start;
		}

		/// <summary>The first unit of the value of the key whose opening quote is at <paramref name="start"/>.</summary>
		public static int ValueAfterKey(byte* data, int length, int start)
		{
			var colon = JsonTextSearch<TUnits>.SkipWhitespaces(data, length,
				JsonTextSearch<TUnits>.EndOfText(data, length, start + 1) + 1);

			return JsonTextSearch<TUnits>.SkipWhitespaces(data, length, colon + 1);
		}

		private static bool Add(ulong value, int start, JsonSeenSet* set, JsonOperationResult* result)
		{
			if (Hint.Likely(set->TryAdd(value, start)))
				return true;

			JsonOperationResult.SeenCapacityExceeded(start, set->Capacity, out *result);
			return false;
		}

		private static bool Contains(ulong value, JsonSeenSet* set)
		{
			var cursor = -1;
			return set->Find(value, ref cursor) >= 0;
		}

		private static bool ContainsText(byte* data, int length, int start, ulong hash, JsonSeenSet* set)
		{
			var cursor = -1;

			for (var entry = set->Find(hash, ref cursor); Hint.Unlikely(entry >= 0); entry = set->Find(hash, ref cursor))
			{
				if (AreEqual(data, length, set->PositionOf(entry) + 1, start + 1))
					return true;
			}

			return false;
		}

		// Two strings, by their first units
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static bool AreEqual(byte* data, int length, int first, int second)
		{
			var a = new JsonKeyReader<TUnits>(data, first, JsonTextSearch<TUnits>.EndOfText(data, length, first));
			var b = new JsonKeyReader<TUnits>(data, second, JsonTextSearch<TUnits>.EndOfText(data, length, second));
			int c;

			do
			{
				c = a.Next();

				if (c != b.Next())
					return false;
			} while (c >= 0);

			return true;
		}

		/// <summary>
		/// A hash of the string's UTF-8 text, escapes decoded, from its first unit to its closing quote.
		/// </summary>
		/// <remarks>Up to 16 bytes are taken as the first 8 and the last 8 (which overlap, or are the same), so nothing branches
		/// on the length of a usual key. Longer text is hashed 8 bytes at a time.</remarks>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static ulong HashText(byte* data, int length, int start, int end)
		{
			return Hint.Likely(TryHashPlainText(data, length, start, end, out var hash)) ? hash : HashLongText(data, start, end);
		}

		// Up to 16 units that are hashed as they are
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool TryHashPlainText(byte* data, int length, int start, int end, out ulong hash)
		{
			var count = end - start;
			hash = 0;

			// 8 units can be loaded, whatever is after the text
			if (Hint.Unlikely(count > 16 | length - start < 8))
				return false;

			var mask = LowBytes(math.min(count, 8));
			var first = default(TUnits).LoadNarrow(data, start);
			var last = default(TUnits).LoadNarrow(data, start + math.max(count - 8, 0));

			if (Hint.Unlikely(((OtherThanPlain(first) | OtherThanPlain(last)) & mask) != 0))
				return false;

			hash = HashShort(first & mask, last & mask, count);
			return true;
		}

		/// <summary>The first 8 units of a key, and 0 for those past its end. The input has to have 8 after its opening quote.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static ulong FirstUnits(byte* data, int start, int end)
		{
			return default(TUnits).LoadNarrow(data, start + 1) & LowBytes(math.min(end - start - 2, 8));
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static ulong HashLongText(byte* data, int start, int end)
		{
			// Short, but with other units than plain ones or near the end of the input
			if (end - start <= 16)
				return HashDecodedText(data, start, end);

			var hash = HashSeed;
			var last = default(TUnits).LoadNarrow(data, end - 8);
			var others = OtherThanPlain(last);

			for (var index = start; end - index >= 8; index += 8)
			{
				var chunk = default(TUnits).LoadNarrow(data, index);

				others |= OtherThanPlain(chunk);
				hash = Mix(hash, chunk);
			}

			return others == 0 ? Mix(Mix(hash, last), (ulong)(end - start)) : HashDecodedText(data, start, end);
		}

		// The same hash of decoded text
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static ulong HashDecodedText(byte* data, int start, int end)
		{
			var reader = new JsonKeyReader<TUnits>(data, start, end);
			var hash = HashSeed;
			var chunk = 0ul;
			var first = 0ul;

			// The last 8 bytes, the last one on top
			var last = 0ul;
			var count = 0;

			for (var c = reader.Next(); c >= 0; c = reader.Next())
			{
				chunk |= (ulong)c << (count & 7) * 8;
				last = last >> 8 | (ulong)c << 56;
				count++;

				if ((count & 7) != 0)
					continue;

				first = math.select(first, chunk, count == 8);
				hash = Mix(hash, chunk);
				chunk = 0;
			}

			if (count > 16)
				return Mix(Mix(hash, last), (ulong)count);

			return count >= 8 ? HashShort(first, last, count) : HashShort(chunk, chunk, count);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong HashShort(ulong first, ulong last, int count) => Mix(Mix(HashSeed ^ (ulong)count, first), last);

		// Of a number of bytes from 0 to 8
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong LowBytes(int count) => ~(ulong.MaxValue << (count * 4) << (count * 4));

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong Mix(ulong hash, ulong chunk)
		{
			hash = (hash ^ chunk) * HashPrime;
			return hash ^ hash >> 32;
		}

		/// <summary>0x80 in the first byte that isn't hashed as it is: a backslash, and beyond ASCII for UTF-16 only, whose units
		/// aren't the UTF-8 bytes. Bytes after it may have it by mistake.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong OtherThanPlain(ulong bytes)
		{
			const ulong low = 0x0101_0101_0101_0101ul;
			const ulong high = 0x8080_8080_8080_8080ul;

			var backslash = bytes ^ low * '\\';
			var wide = default(TUnits).BytesPerUnit == 2 ? bytes : 0ul;

			// UTF-16 units beyond ASCII can also be narrowed to 0
			var zero = default(TUnits).BytesPerUnit == 2 ? (bytes - low) & ~bytes : 0ul;

			return (((backslash - low) & ~backslash) | wide | zero) & high;
		}

		// Whole numbers as they are, decimals as the bits of their double
		private static ulong ReadNumber(byte* data, int length, int index, bool isLong, bool isUnsigned)
		{
			var units = default(TUnits);
			var isNegative = units.Load(data, index) == '-';

			if (isNegative)
				index++;

			if (isLong)
			{
				var magnitude = units.ParseDigits(data, index, units.GetNumberLength(data, index, length - index, isNegative));
				return (ulong)(isNegative ? -magnitude : magnitude);
			}

			if (Hint.Unlikely(isUnsigned))
			{
				// Only -0 has a sign
				JsonUnsignedNumbers<TUnits>.TryRead(data, length, index, out _, out var unsigned);
				return unsigned;
			}

			JsonDecimalParts parts;

			if (JsonScanner<TUnits>.HasDigitMask == false || length - index < DigitClassifier.WindowUnits ||
			    JsonScanner<TUnits>.ScanDecimalWindow(data, index, out parts) < 0)
			{
				JsonOperationResult ignored = default;
				units.ParseDecimalNumber(data, length, ref index, ref ignored, out parts.Whole, out parts.Fraction, out parts.Exponent);
			}

			var value = units.ParseFloat64(data, parts.Whole, parts.Fraction, parts.Exponent);

			// -0 is 0
			return value == 0.0 ? 0ul : math.asulong(isNegative ? -value : value);
		}
	}
}
