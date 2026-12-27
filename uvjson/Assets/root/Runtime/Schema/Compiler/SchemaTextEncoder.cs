using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation.Core;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Unity.Burst;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Compiler
{
	/// <summary>Turns the text of a schema into UTF-8 for the compiler, and the compiler's positions back.</summary>
	[BurstCompile]
	internal static unsafe class SchemaTextEncoder
	{
		/// <summary>Two units of a surrogate pair take four bytes, any other unit up to three.</summary>
		public const int MaxBytesPerUnit = 3;

		/// <param name="utf8">With room for <see cref="MaxBytesPerUnit"/> times the length.</param>
		/// <param name="loneSurrogate">Where the first half of a pair without the other one is, which UTF-8 can't have, or -1.</param>
		[BurstCompile(DisableSafetyChecks = true)]
		public static void ToUtf8(ushort* text, int length, byte* utf8, out int byteCount, out int loneSurrogate)
		{
			var index = 0;
			var output = utf8;
			loneSurrogate = -1;

			while (index < length)
			{
				// Four ASCII units at once
				while (length - index >= 4 && (*(ulong*)(text + index) & 0xFF80_FF80_FF80_FF80ul) == 0)
				{
					var units = *(ulong*)(text + index);
					units = (units | units >> 8) & 0x0000_FFFF_0000_FFFFul;
					*(uint*)output = (uint)(units | units >> 16);

					output += 4;
					index += 4;
				}

				if (index >= length)
					break;

				var unit = (uint)text[index++];

				if (unit < 0x80)
				{
					*output++ = (byte)unit;
				}
				else if (unit < 0x800)
				{
					*output++ = (byte)(0xC0 | unit >> 6);
					*output++ = (byte)(0x80 | unit & 0x3F);
				}
				else if (unit - 0xD800 >= 0x800)
				{
					*output++ = (byte)(0xE0 | unit >> 12);
					*output++ = (byte)(0x80 | unit >> 6 & 0x3F);
					*output++ = (byte)(0x80 | unit & 0x3F);
				}
				else if (unit < 0xDC00 && index < length && (uint)text[index] - 0xDC00 < 0x400)
				{
					var code = 0x10000 + (unit - 0xD800 << 10) + (text[index++] - 0xDC00u);

					*output++ = (byte)(0xF0 | code >> 18);
					*output++ = (byte)(0x80 | code >> 12 & 0x3F);
					*output++ = (byte)(0x80 | code >> 6 & 0x3F);
					*output++ = (byte)(0x80 | code & 0x3F);
				}
				else
				{
					loneSurrogate = index - 1;
					break;
				}
			}

			byteCount = (int)(output - utf8);
		}

		/// <summary>An error in the UTF-8 text as one in the text it was made from.</summary>
		public static JsonOperationResult PositionInUtf16(in JsonOperationResult result, byte* utf8, int byteCount, ushort* text)
		{
			var tokenEnd = result.TokenLength == ushort.MaxValue
				? JsonErrorToken<Utf8CodeUnits>.TokenEnd(utf8, byteCount, result.TokenStart, true)
				: result.TokenStart + result.TokenLength;

			var tokenStart = UnitsBefore(utf8, result.TokenStart);
			var index = tokenStart + UnitsBefore(utf8 + result.TokenStart, result.CharacterIndex - result.TokenStart);
			var tokenLength = UnitsBefore(utf8 + result.TokenStart, tokenEnd - result.TokenStart);
			var metadata = (uint)result.ErrorMetadata;

			switch (result.ErrorCode)
			{
				// The length of the name
				case JsonOperationError.FoundUnresolvedReference:
				case JsonOperationError.DuplicateAnchorDeclaration:
					metadata = (uint)tokenLength;
					break;

				// The first byte of the character that is wrong there
				default:
					if (metadata >= 0x80 && result.CharacterIndex < byteCount && metadata == utf8[result.CharacterIndex])
						metadata = text[index];
					break;
			}

			return result.WithMetadata(metadata).WithToken(index, tokenStart, math.min(tokenLength, ushort.MaxValue));
		}

		// Of UTF-16
		private static int UnitsBefore(byte* utf8, int byteCount)
		{
			var units = 0;

			for (var i = 0; i < byteCount; i++)
				units += ((utf8[i] & 0xC0) != 0x80 ? 1 : 0) + (utf8[i] >= 0xF0 ? 1 : 0);

			return units;
		}
	}
}
