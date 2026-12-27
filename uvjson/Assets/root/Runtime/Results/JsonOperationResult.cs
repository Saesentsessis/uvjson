using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Saesentsessis.Json.Schema.Validation.Core;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Results
{
	[BurstCompile]
	[StructLayout(LayoutKind.Sequential)]
	public readonly partial struct JsonOperationResult
	{
		private const string SuccessText = "Success";

		public readonly JsonOperationError ErrorCode;

		/// <summary>
		/// Length of the faulty token in code units, from <see cref="TokenStart"/>: a whole string or key with its quotes, a
		/// whole number or literal, or one structural character. 0 if the error isn't about a token, such as input that ends
		/// too early. 65535 means "at least": <see cref="GetToken(ReadOnlySpan{byte})"/> gives all of it.
		/// </summary>
		public readonly ushort TokenLength;

		/// <summary>
		/// Where the error is, in code units (bytes for UTF-8, chars for UTF-16). For an error inside a token, such as a wrong
		/// escape in a string, the exact unit; otherwise the start of the token.
		/// </summary>
		public readonly int CharacterIndex;

		/// <summary>
		/// Depends on <see cref="ErrorCode"/>: the limit a value breaks, or the character found in the low 32 bits. Where the
		/// error can be inside a token, the high 32 bits are the units from <see cref="TokenStart"/> to
		/// <see cref="CharacterIndex"/>.
		/// </summary>
		public readonly ulong ErrorMetadata;

		/// <summary>Where the faulty token starts: <see cref="CharacterIndex"/>, or before it if the error is inside the token.</summary>
		public int TokenStart => HasTokenOffset ? CharacterIndex - (int)(ErrorMetadata >> 32) : CharacterIndex;

		// The others need all of the metadata, and are always reported at the start of their token
		private bool HasTokenOffset => ErrorCode is not (JsonOperationError.StreamOutOfRange or JsonOperationError.MissingRequiredFields or
			JsonOperationError.StringLengthOutOfRange or JsonOperationError.WholeNumberIsTooSmall or
			JsonOperationError.WholeNumberIsTooLarge or JsonOperationError.UnsignedNumberIsTooSmall or
			JsonOperationError.UnsignedNumberIsTooLarge or JsonOperationError.DecimalNumberIsTooSmall or
			JsonOperationError.DecimalNumberIsTooLarge);

		/// <summary>
		/// The call failed for a usage or resource reason (depth limit, uncreated context or schema view), not because
		/// the input is invalid.
		/// </summary>
		public bool IsResourceError => ((ushort)ErrorCode & 0xFF00) == 0x0900;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private JsonOperationResult(JsonOperationError errorCode, int characterIndex, ushort tokenLength = 0, ulong metadata = 0ul)
		{
			ErrorCode = errorCode;
			TokenLength = tokenLength;
			CharacterIndex = characterIndex;
			ErrorMetadata = metadata;
		}

		internal JsonOperationResult WithToken(int characterIndex, int tokenStart, int tokenLength)
		{
			var metadata = HasTokenOffset
				? (uint)ErrorMetadata | (ulong)(uint)(characterIndex - tokenStart) << 32
				: ErrorMetadata;

			return new JsonOperationResult(ErrorCode, characterIndex, (ushort)tokenLength, metadata);
		}

		/// <summary>With another value in the low half of the metadata.</summary>
		internal JsonOperationResult WithMetadata(uint metadata)
		{
			return new JsonOperationResult(ErrorCode, CharacterIndex, TokenLength, ErrorMetadata & 0xFFFF_FFFF_0000_0000ul | metadata);
		}

		/// <summary>For an input that starts with units the compiler didn't get.</summary>
		internal JsonOperationResult MovedBy(int units)
		{
			return new JsonOperationResult(ErrorCode, CharacterIndex + units, TokenLength, ErrorMetadata);
		}

		/// <summary>
		/// The faulty token, as a slice of the input that was validated. Empty if there is none (see
		/// <see cref="TokenLength"/>).
		/// </summary>
		public unsafe ReadOnlySpan<byte> GetToken(ReadOnlySpan<byte> input)
		{
			fixed (byte* data = input)
			{
				var range = TokenRange<Utf8CodeUnits>(data, input.Length);
				return input.Slice(range.start, range.length);
			}
		}

		/// <inheritdoc cref="GetToken(ReadOnlySpan{byte})"/>
		public unsafe ReadOnlySpan<char> GetToken(ReadOnlySpan<char> input)
		{
			fixed (char* data = input)
			{
				var range = TokenRange<Utf16CodeUnits>((byte*)data, input.Length);
				return input.Slice(range.start, range.length);
			}
		}

		/// <summary>
		/// The first required key that a <see cref="JsonOperationError.MissingRequiredFields"/> object doesn't have, in the
		/// schema's order, as UTF-8. Empty for other errors.
		/// </summary>
		/// <param name="schema">The schema the document was validated against. The span is valid as long as it is.</param>
		public unsafe ReadOnlySpan<byte> GetMissingKey(in JsonSchemaView schema)
		{
			schema.CheckRead();
			var property = (uint)ErrorMetadata;

			if (ErrorCode != JsonOperationError.MissingRequiredFields || schema.IsCreated == false ||
			    property >= (uint)schema.PropertyCount)
				return default;

			return new ReadOnlySpan<byte>(schema.Keys + schema.Properties[property].KeyOffset, schema.Properties[property].KeyLength);
		}

		/// <summary>How many required keys a <see cref="JsonOperationError.MissingRequiredFields"/> object doesn't have.</summary>
		public int MissingKeyCount => ErrorCode == JsonOperationError.MissingRequiredFields ? (int)(ErrorMetadata >> 32) : 0;

		// Never outside the input, even if it isn't the one that was validated
		private unsafe RangeInt TokenRange<TUnits>(byte* data, int length) where TUnits : unmanaged, ICodeUnits
		{
			var start = math.clamp(TokenStart, 0, length);

			if (TokenLength == 0)
				return new RangeInt(start, 0);

			var end = TokenLength == ushort.MaxValue
				? JsonErrorToken<TUnits>.TokenEnd(data, length, start, false)
				: math.min(start + TokenLength, length);

			return new RangeInt(start, end - start);
		}

		// The message without a position. The data is the input, or null if the caller doesn't have it, and the schema can be
		// a default one
		private unsafe bool ConstructPrefix<TUnits>(out FixedString512Bytes result, byte* data, int length, in JsonSchemaView schema)
			where TUnits : unmanaged, ICodeUnits
		{
			if (ErrorCode == JsonOperationError.None)
			{
				result = default;
				return false;
			}

			if (_errorCodeMap.IsCreated == false)
				CreateErrorCodeMap();

			if (_errorCodeMap.TryGetValue((ushort)ErrorCode, out var prefix) == false)
			{
				result = $"Undefined error code: {ErrorCode.ToString()}.";
				return false;
			}

			result = prefix;
			var meta = ErrorMetadata;

			// Not every error requires prefix
			switch (ErrorCode)
			{
				case JsonOperationError.InvalidValueToken:
				case JsonOperationError.ExpectedObjectKey:
				case JsonOperationError.ExpectedColon:
				case JsonOperationError.InvalidUnicodeEscapeCharacter:
				case JsonOperationError.InvalidEscapeCharacter:
					AppendFoundCharacter<TUnits>(ref result, data, length);
					result.Add((byte)'.');
					break;

				// Stream
				case JsonOperationError.ScopeDepthLimitExceeded:
				case JsonOperationError.ScratchCapacityExceeded:
				case JsonOperationError.SeenCapacityExceeded:
					result.Append(UnsafeUtility.As<ulong, int>(ref meta));
					result.Add((byte)'.');
					break;
				case JsonOperationError.FoundUnresolvedReference:
				case JsonOperationError.DuplicateAnchorDeclaration:
					if (data == null)
					{
						// The name is in the input: end the message before its quote
						result.Length -= 2;
						result.Add((byte)'.');
						break;
					}

					var name = TokenRange<TUnits>(data, length);
					JsonErrorToken<TUnits>.Append(ref result, data, name.start, name.end, name.start);
					result.Add((byte)'\'');
					result.Add((byte)'.');
					break;
				case JsonOperationError.StreamOutOfRange:
					var min = (int)(meta >> 32);
					var max = (int)(meta & 0x00000000FFFFFFFFUL);
					result.Append(min);
					result.Add((byte)':');
					result.Append(max);
					result.Add((byte)']');
					result.Add((byte)'.');
					break;

				case JsonOperationError.InvalidObjectContinuation:
					AppendFoundCharacter<TUnits>(ref result, data, length);
					result.Append((FixedString32Bytes)", expected ',' or '}'.");
					break;
				case JsonOperationError.InvalidArrayContinuation:
					AppendFoundCharacter<TUnits>(ref result, data, length);
					result.Append((FixedString32Bytes)", expected ',' or ']'.");
					break;

				case JsonOperationError.UnescapedControlCharacter:
				case JsonOperationError.LoneSurrogate:
				case JsonOperationError.LoneSurrogateEscape:
					AppendHex(ref result, meta, 4);
					result.Add((byte)'.');
					break;
				case JsonOperationError.InvalidUtf8Sequence:
					AppendHex(ref result, meta, 2);
					result.Add((byte)'.');
					break;

				case JsonOperationError.MissingRequiredFields:
					AppendMissingKeys(ref result, schema);
					break;

				case JsonOperationError.StringLengthOutOfRange:
					AppendLengthLimit(ref result, (uint)(meta >> 32), (uint)meta);
					break;

				case JsonOperationError.WholeNumberIsTooSmall:
				case JsonOperationError.WholeNumberIsTooLarge:
					result.Append(math.aslong(meta));
					result.Add((byte)'.');
					break;

				case JsonOperationError.UnsignedNumberIsTooSmall:
				case JsonOperationError.UnsignedNumberIsTooLarge:
					result.Append(meta);
					result.Add((byte)'.');
					break;

				case JsonOperationError.DecimalNumberIsTooSmall:
				case JsonOperationError.DecimalNumberIsTooLarge:
					AppendDecimal(ref result, math.asdouble(meta));
					result.Add((byte)'.');
					break;
			}

			return true;
		}

		// Fixed strings can't print a double, and most limits are whole numbers, which a float would round from 2^24 on
		private static void AppendDecimal(ref FixedString512Bytes result, double value)
		{
			if (value == math.trunc(value) && math.abs(value) < 1L << 53)
				result.Append((long)value);
			else
				result.Append((float)value);
		}

		// "required key 'name' and 2 more.", or without the schema "3 required keys."
		private unsafe void AppendMissingKeys(ref FixedString512Bytes result, in JsonSchemaView schema)
		{
			var count = MissingKeyCount;

			schema.CheckRead();

			if (schema.IsCreated && (uint)ErrorMetadata < (uint)schema.PropertyCount)
			{
				var property = schema.Properties + (uint)ErrorMetadata;
				var key = schema.Keys + property->KeyOffset;

				result.Append((FixedString32Bytes)"required key '");
				JsonErrorToken<Utf8CodeUnits>.Append(ref result, key, 0, property->KeyLength, 0);
				result.Add((byte)'\'');

				if (count > 1)
				{
					result.Append((FixedString32Bytes)" and ");
					result.Append(count - 1);
					result.Append((FixedString32Bytes)" more");
				}
			}
			else
			{
				result.Append(count);
				result.Append(count == 1 ? (FixedString32Bytes)" required key" : (FixedString32Bytes)" required keys");
			}

			result.Add((byte)'.');
		}

		// "<length>, expected at least <limit>." or "at most": the broken limit is on the other side of the length
		private static void AppendLengthLimit(ref FixedString512Bytes result, uint length, uint limit)
		{
			result.Append((long)length);
			result.Append(length < limit ? (FixedString32Bytes)", expected at least " : (FixedString32Bytes)", expected at most ");
			result.Append((long)limit);
			result.Add((byte)'.');
		}

		// Upper-case hex, exactly `digits` digits
		internal static void AppendHex(ref FixedString512Bytes result, ulong value, int digits)
		{
			for (var shift = (digits - 1) * 4; shift >= 0; shift -= 4)
			{
				var digit = (int)((value >> shift) & 0xF);
				result.Add((byte)(digit < 10 ? '0' + digit : 'A' + digit - 10));
			}
		}

		/// <summary>
		/// The message with the line and column of the error, and the faulty token: all of it if it's short, otherwise the part
		/// around the error.
		/// </summary>
		/// <param name="data">The input that was validated.</param>
		/// <param name="showToken">
		/// False leaves the token out. It is a piece of the input, so a log can end up with private data from it.
		/// </param>
		public unsafe FixedString512Bytes ToFixedString(ReadOnlySpan<byte> data, bool showToken = true)
		{
			fixed (byte* dataPtr = data)
				return ToFixedString(dataPtr, data.Length, showToken);
		}

		/// <summary>
		/// As <see cref="ToFixedString(ReadOnlySpan{byte}, bool)"/>, and with the name of a missing required key, which only
		/// the schema has.
		/// </summary>
		/// <param name="data">The input that was validated.</param>
		/// <param name="schema">The schema it was validated against.</param>
		/// <param name="showToken">See <see cref="ToFixedString(ReadOnlySpan{byte}, bool)"/>.</param>
		public unsafe FixedString512Bytes ToFixedString(ReadOnlySpan<byte> data, in JsonSchemaView schema, bool showToken = true)
		{
			fixed (byte* dataPtr = data)
				return Message(dataPtr, data.Length, schema, showToken);
		}

		/// <inheritdoc cref="ToFixedString(ReadOnlySpan{byte}, in JsonSchemaView, bool)"/>
		public unsafe FixedString512Bytes ToFixedString(ReadOnlySpan<char> data, in JsonSchemaView schema, bool showToken = true)
		{
			fixed (char* dataPtr = data)
				return Message(dataPtr, data.Length, schema, showToken);
		}

		/// <inheritdoc cref="ToFixedString(ReadOnlySpan{byte}, bool)"/>
		public unsafe FixedString512Bytes ToFixedString(byte* data, int length, bool showToken = true)
		{
			return Message(data, length, default, showToken);
		}

		private unsafe FixedString512Bytes Message(byte* data, int length, in JsonSchemaView schema, bool showToken)
		{
			// Empty input has no address
			var none = default(byte);

			if (ConstructPrefix<Utf8CodeUnits>(out var result, data == null ? &none : data, length, schema) == false)
				return result;

			AppendPosition<Utf8CodeUnits>(ref result, CharacterIndex, data, length);

			if (showToken)
				AppendToken<Utf8CodeUnits>(ref result, data, length);

			return result;
		}

		/// <inheritdoc cref="ToFixedString(ReadOnlySpan{byte}, bool)"/>
		public unsafe FixedString512Bytes ToFixedString(ReadOnlySpan<char> data, bool showToken = true)
		{
			fixed (char* dataPtr = data)
				return ToFixedString(dataPtr, data.Length, showToken);
		}

		/// <inheritdoc cref="ToFixedString(ReadOnlySpan{byte}, bool)"/>
		public unsafe FixedString512Bytes ToFixedString(char* data, int length, bool showToken = true)
		{
			return Message(data, length, default, showToken);
		}

		private unsafe FixedString512Bytes Message(char* data, int length, in JsonSchemaView schema, bool showToken)
		{
			var none = default(char);

			if (ConstructPrefix<Utf16CodeUnits>(out var result, (byte*)(data == null ? &none : data), length, schema) == false)
				return result;

			AppendPosition<Utf16CodeUnits>(ref result, CharacterIndex, (byte*)data, length);

			if (showToken)
				AppendToken<Utf16CodeUnits>(ref result, (byte*)data, length);

			return result;
		}

		/// <summary>
		/// "Success", or the message with the index of the error. Use <see cref="ToString(ReadOnlySpan{byte}, bool)"/> with the
		/// input for its line, column and token.
		/// </summary>
		public override unsafe string ToString()
		{
			if (ErrorCode == JsonOperationError.None)
				return SuccessText;

			if (ConstructPrefix<Utf8CodeUnits>(out var result, null, 0, default))
			{
				result.Append((FixedString32Bytes)" (index ");
				result.Append(CharacterIndex);
				result.Add((byte)')');
			}

			return result.ToString();
		}

		/// <summary>"Success", or the message as <see cref="ToFixedString(ReadOnlySpan{byte}, bool)"/> gives it.</summary>
		/// <inheritdoc cref="ToFixedString(ReadOnlySpan{byte}, bool)"/>
		public string ToString(ReadOnlySpan<byte> data, bool showToken = true)
		{
			return ErrorCode == JsonOperationError.None ? SuccessText : ToFixedString(data, showToken).ToString();
		}

		/// <inheritdoc cref="ToString(ReadOnlySpan{byte}, bool)"/>
		public string ToString(ReadOnlySpan<char> data, bool showToken = true)
		{
			return ErrorCode == JsonOperationError.None ? SuccessText : ToFixedString(data, showToken).ToString();
		}

		/// <summary>"Success", or the message as <see cref="ToFixedString(ReadOnlySpan{byte}, in JsonSchemaView, bool)"/> gives it.</summary>
		/// <inheritdoc cref="ToFixedString(ReadOnlySpan{byte}, in JsonSchemaView, bool)"/>
		public string ToString(ReadOnlySpan<byte> data, in JsonSchemaView schema, bool showToken = true)
		{
			return ErrorCode == JsonOperationError.None ? SuccessText : ToFixedString(data, schema, showToken).ToString();
		}

		/// <inheritdoc cref="ToString(ReadOnlySpan{byte}, in JsonSchemaView, bool)"/>
		public string ToString(ReadOnlySpan<char> data, in JsonSchemaView schema, bool showToken = true)
		{
			return ErrorCode == JsonOperationError.None ? SuccessText : ToFixedString(data, schema, showToken).ToString();
		}

		private unsafe void AppendToken<TUnits>(ref FixedString512Bytes result, byte* data, int length)
			where TUnits : unmanaged, ICodeUnits
		{
			var range = TokenRange<TUnits>(data, length);

			// These messages already show the name
			if (range.length == 0 || ErrorCode is JsonOperationError.FoundUnresolvedReference or
				    JsonOperationError.DuplicateAnchorDeclaration)
				return;

			// And these the character, which can be all of the token
			if (ErrorCode is JsonOperationError.InvalidValueToken or JsonOperationError.ExpectedObjectKey or
			    JsonOperationError.ExpectedColon or JsonOperationError.InvalidObjectContinuation or
			    JsonOperationError.InvalidArrayContinuation)
			{
				var ignored = default(FixedString512Bytes);

				if (JsonErrorToken<TUnits>.AppendCharacter(ref ignored, data, range.start, range.end) == range.length)
					return;
			}

			result.Add((byte)':');
			result.Add((byte)' ');
			JsonErrorToken<TUnits>.Append(ref result, data, range.start, range.end, math.clamp(CharacterIndex, range.start, range.end));
		}

		private static unsafe void AppendPosition<TUnits>(ref FixedString512Bytes result, int index, byte* data, int length)
			where TUnits : unmanaged, ICodeUnits
		{
			if (result.Length + 26 > FixedString512Bytes.UTF8MaxLengthInBytes)
				return;

			index = math.min(index, length);

			var line = 1 + JsonTextSearch<TUnits>.CountLineEnds(data, index, out var lineStart);

			result.Add((byte)' ');
			result.Add((byte)'(');
			result.Append(line);
			result.Add((byte)':');
			result.Append(index - lineStart + 1);
			result.Add((byte)')');
		}

		// The rest of "got '", with the code of the character for the ones that look alike or like nothing. The metadata
		// has only one unit of it: in UTF-8 that can be a part of it
		private unsafe void AppendFoundCharacter<TUnits>(ref FixedString512Bytes result, byte* data, int length)
			where TUnits : unmanaged, ICodeUnits
		{
			var unit = (char)ErrorMetadata;

			if (data != null && (uint)CharacterIndex >= (uint)length)
			{
				result.Append((FixedString32Bytes)"end of input'");
				return;
			}

			if (data != null)
				JsonErrorToken<TUnits>.AppendCharacter(ref result, data, CharacterIndex, length);
			else if ((uint)(unit - 0x80) < 0x80u)
			{
				// Without the input this can be a character of UTF-16 or a byte of UTF-8
				result.Append((FixedString32Bytes)"\\x");
				AppendHex(ref result, unit, 2);
				result.Add((byte)'\'');
				return;
			}
			else
				JsonErrorToken<Utf16CodeUnits>.AppendCharacter(ref result, (byte*)&unit, 0, 1);

			result.Append((FixedString32Bytes)"' (");

			if (data != null)
				JsonErrorToken<TUnits>.AppendCode(ref result, data, CharacterIndex, length);
			else
				JsonErrorToken<Utf16CodeUnits>.AppendCode(ref result, (byte*)&unit, 0, 1);

			result.Add((byte)')');
		}
	}
}
