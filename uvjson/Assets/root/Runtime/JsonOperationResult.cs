using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema
{
	[BurstCompile]
	[StructLayout(LayoutKind.Sequential)]
	public readonly partial struct JsonOperationResult
	{
		public readonly JsonOperationError ErrorCode;
		public readonly ushort TokenLength; // ToDo
		public readonly int CharacterIndex;
		public readonly ulong ErrorMetadata;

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

		private bool ConstructPrefix(out FixedString512Bytes result)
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
					AppendCharacter(ref result, (char)meta);
					result.Add((byte)'\'');
					result.Add((byte)'.');
					break;

				// Stream
				case JsonOperationError.ScopeDepthLimitExceeded:
				case JsonOperationError.ScratchCapacityExceeded:
				case JsonOperationError.DuplicateArrayElement:
					result.Append(UnsafeUtility.As<ulong, int>(ref meta));
					result.Add((byte)'.');
					break;
				case JsonOperationError.FoundUnresolvedReference:
				case JsonOperationError.DuplicateAnchorDeclaration:
					result.Append(CharacterIndex);
					result.Append(CharacterIndex + UnsafeUtility.As<ulong, int>(ref meta));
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
					AppendCharacter(ref result, (char)meta);
					result.Append((FixedString32Bytes)"', expected ',' or '}'.");
					break;
				case JsonOperationError.InvalidArrayContinuation:
					AppendCharacter(ref result, (char)meta);
					result.Append((FixedString32Bytes)"', expected ',' or ']'.");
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

				case JsonOperationError.WholeNumberIsTooSmall:
				case JsonOperationError.WholeNumberIsTooLarge:
					result.Append(math.aslong(meta));
					result.Add((byte)'.');
					break;

				case JsonOperationError.DecimalNumberIsTooSmall:
				case JsonOperationError.DecimalNumberIsTooLarge:
					result.Append((float)math.asdouble(meta));
					result.Add((byte)'.');
					break;
			}

			return true;
		}

		// Upper-case hex, exactly `digits` digits
		private static void AppendHex(ref FixedString512Bytes result, ulong value, int digits)
		{
			for (var shift = (digits - 1) * 4; shift >= 0; shift -= 4)
			{
				var digit = (int)((value >> shift) & 0xF);
				result.Add((byte)(digit < 10 ? '0' + digit : 'A' + digit - 10));
			}
		}

		public unsafe FixedString512Bytes ToFixedString(ReadOnlySpan<byte> data)
		{
			fixed (byte* dataPtr = data)
				return ToFixedString(dataPtr, data.Length);
		}

		public unsafe FixedString512Bytes ToFixedString(byte* data, int length)
		{
			if (ConstructPrefix(out var result))
				AppendPosition(ref result, CharacterIndex, data, length);

			return result;
		}

		public unsafe FixedString512Bytes ToFixedString(ReadOnlySpan<char> data)
		{
			fixed (char* dataPtr = data)
				return ToFixedString(dataPtr, data.Length);
		}
		
		public unsafe FixedString512Bytes ToFixedString(char* data, int length)
		{
			if (ConstructPrefix(out var result))
				AppendPosition(ref result, CharacterIndex, data, length);

			return result;
		}

		[BurstCompile(DisableSafetyChecks = true)]
		private static unsafe void AppendPosition(ref FixedString512Bytes result, int index, byte* data, int length)
		{
			var line = 1;
			var lineStartIndex = 0;

			index = math.min(index, length);

			for (var i = 0; i < index; i++)
			{
				if (data[i] != (byte)'\n')
					continue;

				line++;
				lineStartIndex = i + 1;
			}

			if (result.Length + 26 > FixedString512Bytes.UTF8MaxLengthInBytes)
				return;

			result.Add((byte)' ');
			result.Add((byte)'(');
			result.Append(line);
			result.Add((byte)':');
			result.Append(index - lineStartIndex + 1);
			result.Add((byte)')');
		}

		private static unsafe void AppendPosition(ref FixedString512Bytes result, int index, char* data, int length)
		{
			var line = 1;
			var lineStartIndex = 0;

			index = math.min(index, length);

			for (var i = 0; i < index; i++)
			{
				if (data[i] != '\n')
					continue;

				line++;
				lineStartIndex = i + 1;
			}

			if (result.Length + 26 > FixedString512Bytes.UTF8MaxLengthInBytes)
				return;
	
			result.Add((byte)' ');
			result.Add((byte)'(');
			result.Append(line);
			result.Add((byte)':');
			result.Append(index - lineStartIndex + 1);
			result.Add((byte)')');
		}

		private static void AppendCharacter(ref FixedString512Bytes result, char c)
		{
			switch (c)
			{
				case '\n':
					result.Add((byte)'\\');
					result.Add((byte)'n');
					break;
				case '\t':
					result.Add((byte)'\\');
					result.Add((byte)'t');
					break;
				case '\b':
					result.Add((byte)'\\');
					result.Add((byte)'b');
					break;
				default:
					result.Append(c);
					break;
			}
		}
	}
}