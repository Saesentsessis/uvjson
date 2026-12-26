using System;
using System.Globalization;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// The length a schema's string limits compare: every way to count, in both encodings, on inputs short enough for the
	/// single-pass validator and long enough for the two-stage one, against an independent decoder.
	/// </summary>
	public class StringLengthTests
	{
		// More than JsonValidator.TwoStageMinimumLength
		private const int TwoStagePadding = 200;

		private const string Emoji = "\uD83D\uDE00";

		private static readonly string[] Pieces =
		{
			"a", "Z", " ", "12345678", "a longer run of plain text, over 32 units", "é", "Ж", "日", "\uFFFD", Emoji,
			"\\n", "\\\"", "\\\\", "\\/", "\\u0041", "\\u00E9", "\\uD7FF", "\\ud83d\\ude00", "\\uDBFF\\uDFFF", "\\uE000"
		};

		// Raw is the text between the quotes
		[TestCase("abc", 3, 3, 3, 3)]
		[TestCase("é", 1, 1, 2, 1)]
		[TestCase("日本", 2, 2, 6, 2)]
		[TestCase(Emoji, 2, 1, 4, 2)]
		[TestCase("\\n", 1, 1, 2, 2)]
		[TestCase("\\u00e9", 1, 1, 6, 6)]
		[TestCase("\\uD83D\\uDE00", 2, 1, 12, 12)]
		[TestCase("a\\\\u0041", 7, 7, 8, 8)]
		public void Length_FollowsTheOption(string raw, int utf16Units, int codePoints, int utf8Input, int utf16Input)
		{
			AssertLength(raw, JsonValidationOptions.None, utf16Units, utf16Units);
			AssertLength(raw, JsonValidationOptions.StringLengthInCodePoints, codePoints, codePoints);
			AssertLength(raw, JsonValidationOptions.StringLengthInInputUnits, utf8Input, utf16Input);
		}

		[Test]
		public void RandomStrings_CountLikeADecoder()
		{
			var random = new Random(20261224);

			for (var i = 0; i < 400; i++)
			{
				var builder = new StringBuilder();

				for (var count = random.Next(1, 12); count > 0; count--)
					builder.Append(Pieces[random.Next(Pieces.Length)]);

				var raw = builder.ToString();
				var decoded = Decode(raw);

				AssertLength(raw, JsonValidationOptions.None, decoded.Length, decoded.Length);
				AssertLength(raw, JsonValidationOptions.StringLengthInInputUnits, Encoding.UTF8.GetByteCount(raw), raw.Length);

				var codePoints = CodePoints(decoded);
				AssertLength(raw, JsonValidationOptions.StringLengthInCodePoints, codePoints, codePoints);
			}
		}

		[Test]
		public void EscapesAtEveryOffset_CountOnce()
		{
			for (var offset = 0; offset < 70; offset++)
			{
				var raw = new string('x', offset) + "\\uD83D\\uDE00" + Emoji + "é\\n";

				AssertLength(raw, JsonValidationOptions.None, offset + 6, offset + 6);
				AssertLength(raw, JsonValidationOptions.StringLengthInCodePoints, offset + 4, offset + 4);
			}
		}

		// Escaped backslashes across the 8-byte chunks, before units that would be an escape after a lone one
		[Test]
		public void BackslashRuns_CountInPairs()
		{
			for (var offset = 0; offset < 36; offset++)
			for (var pairs = 1; pairs < 20; pairs += 1 + pairs / 4)
			{
				var run = new string('x', offset) + new string('\\', pairs * 2);

				AssertLength(run + "u0041", JsonValidationOptions.None, offset + pairs + 5, offset + pairs + 5);
				AssertLength(run + "\\u0041Ж", JsonValidationOptions.StringLengthInCodePoints, offset + pairs + 2,
					offset + pairs + 2);
			}
		}

		// The error is at the opening quote, whatever follows the string
		[TestCase("[ #string(min: 3, max: 5) ]", "[\"abc\", \"ab\"  \n]", 8, 2, 3u, "String length is 2, expected at least 3. (1:9)")]
		[TestCase("[ #string(min: 3, max: 5) ]", "[\"abcdef\"]", 1, 6, 5u, "String length is 6, expected at most 5. (1:2)")]
		[TestCase("[ #string(min: 3) ]", "[\"ab\"]", 1, 2, 3u, "String length is 2, expected at least 3. (1:2)")]
		[TestCase("[ #string(max: 5) ]", "[\"abcdefg\"]", 1, 7, 5u, "String length is 7, expected at most 5. (1:2)")]
		public void Error_StatesTheLengthAndTheBrokenLimit(string schemaText, string json, int index, int length,
			uint limit, string message)
		{
			foreach (var padding in new[] { 0, TwoStagePadding })
			{
				var padded = json + new string(' ', padding);

				foreach (var isUtf16 in new[] { false, true })
				{
					var result = Validate(schemaText, padded, JsonValidationOptions.None, isUtf16);

					Assert.AreEqual(JsonOperationError.StringLengthOutOfRange, result.ErrorCode);
					Assert.AreEqual(index, result.CharacterIndex);
					Assert.AreEqual(length, CountedLength(result));
					Assert.AreEqual(limit, (uint)result.ErrorMetadata);
					StringAssert.EndsWith(message, result.ToFixedString(padded, false).ToString());
				}
			}
		}

		[TestCase("\"\"", JsonOperationError.StringIsEmpty)]
		[TestCase("\"a\\x\"", JsonOperationError.InvalidEscapeCharacter)]
		[TestCase("\"a", JsonOperationError.UnexpectedEndWhileParsingString)]
		[TestCase("1", JsonOperationError.ValueIsNotAString)]
		public void OtherErrors_ComeBeforeTheLength(string json, JsonOperationError expected)
		{
			foreach (var isUtf16 in new[] { false, true })
				Assert.AreEqual(expected, Validate("#string(min: 9)", json, JsonValidationOptions.None, isUtf16).ErrorCode);
		}

		[Test]
		public void BothCountings_AreInvalidArguments()
		{
			const JsonValidationOptions both =
				JsonValidationOptions.StringLengthInCodePoints | JsonValidationOptions.StringLengthInInputUnits;

			foreach (var isUtf16 in new[] { false, true })
				Assert.AreEqual(JsonOperationError.InvalidArguments, Validate("#string", "\"a\"", both, isUtf16).ErrorCode);
		}

		/// <summary>Limits at the expected length pass; one above and one below fail and report that length.</summary>
		private static void AssertLength(string raw, JsonValidationOptions options, int utf8Length, int utf16Length)
		{
			foreach (var padding in new[] { 0, TwoStagePadding })
			{
				// At the start of an input a string is counted by chunks, further in by SIMD windows (see
				// JsonStringLength); the whitespace after it separates it from the next token
				var json = "[" + new string(' ', padding) + "\"" + raw + "\"" + new string(' ', padding % 7) + "]";

				foreach (var isUtf16 in new[] { false, true })
				{
					var length = isUtf16 ? utf16Length : utf8Length;
					var context = $"{raw}, {options}, UTF-{(isUtf16 ? 16 : 8)}, padding {padding}";

					var exact = Validate($"[ #string(min: {length}, max: {length}) ]", json, options, isUtf16);
					Assert.AreEqual(JsonOperationError.None, exact.ErrorCode, $"{context}: counted {CountedLength(exact)}");

					var tooShort = Validate($"[ #string(min: {length + 1}) ]", json, options, isUtf16);
					Assert.AreEqual(JsonOperationError.StringLengthOutOfRange, tooShort.ErrorCode, context);
					Assert.AreEqual(length, CountedLength(tooShort), context);

					if (length == 1)
						continue;

					var tooLong = Validate($"[ #string(max: {length - 1}) ]", json, options, isUtf16);
					Assert.AreEqual(JsonOperationError.StringLengthOutOfRange, tooLong.ErrorCode, context);
					Assert.AreEqual(length, CountedLength(tooLong), context);
				}
			}
		}

		private static int CountedLength(in JsonOperationResult result) => (int)(result.ErrorMetadata >> 32);

		private static JsonOperationResult Validate(string schemaText, string json, JsonValidationOptions options,
			bool isUtf16)
		{
			using var schema = TestUtils.CompileSchema(schemaText);
			var view = schema.AsView();
			var context = JsonValidationContext.ForSchema(view, JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);
			JsonOperationResult result;

			if (isUtf16)
				JsonValidator.ValidateSchemaUtf16(json, view, options, ref context, out result);
			else
				JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(json), view, options, ref context, out result);

			context.Dispose();
			return result;
		}

		private static string Decode(string raw)
		{
			var builder = new StringBuilder();

			for (var i = 0; i < raw.Length; i++)
			{
				if (raw[i] != '\\')
				{
					builder.Append(raw[i]);
					continue;
				}

				i++;

				if (raw[i] == 'u')
				{
					builder.Append((char)ushort.Parse(raw.Substring(i + 1, 4), NumberStyles.HexNumber));
					i += 4;
				}
				else
				{
					builder.Append(raw[i] == 'n' ? '\n' : raw[i]);
				}
			}

			return builder.ToString();
		}

		private static int CodePoints(string text)
		{
			var count = 0;

			foreach (var unit in text)
				count += char.IsLowSurrogate(unit) ? 0 : 1;

			return count;
		}
	}
}
