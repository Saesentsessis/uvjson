using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Saesentsessis.Json.Schema.Validation.Core;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Unity.Collections;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// The token of an error (<see cref="JsonOperationResult.TokenStart"/>, <see cref="JsonOperationResult.TokenLength"/>)
	/// and how messages show it. Every document is validated as UTF-8 and UTF-16, on its own (single-pass if it's short)
	/// and with spaces after it (two-stage).
	/// </summary>
	public class ErrorTokenTests
	{
		private const int TwoStagePadding = 200;

		#region Tokens

		// The token, and where the error is in it
		[TestCase("[12.x]", "12.x", 3, JsonOperationError.MissingFractionDigits)]
		[TestCase("[-1.5e]", "-1.5e", 5, JsonOperationError.MissingExponentDigits)]
		[TestCase("[-]", "-", 1, JsonOperationError.InvalidIntegerPart)]
		[TestCase("[1, 007]", "007", 1, JsonOperationError.LeadingZero)]
		[TestCase("[12abc]", "12abc", 2, JsonOperationError.InvalidArrayContinuation)]
		[TestCase("[truest]", "truest", 4, JsonOperationError.InvalidArrayContinuation)]
		[TestCase("[tru]", "tru", 0, JsonOperationError.InvalidLiteral)]
		[TestCase("[nope, 1]", "nope", 0, JsonOperationError.InvalidLiteral)]
		[TestCase("[1 2]", "2", 0, JsonOperationError.InvalidArrayContinuation)]
		[TestCase("[1 \"two\"]", "\"two\"", 0, JsonOperationError.InvalidArrayContinuation)]
		[TestCase("[\"a\" \"b\"]", "\"b\"", 0, JsonOperationError.InvalidArrayContinuation)]
		[TestCase("[,]", ",", 0, JsonOperationError.InvalidValueToken)]
		[TestCase("[hello]", "hello", 0, JsonOperationError.InvalidValueToken)]
		[TestCase("{\"a\" 1}", "1", 0, JsonOperationError.ExpectedColon)]
		[TestCase("{name: 1}", "name", 0, JsonOperationError.ExpectedObjectKey)]
		[TestCase("{\"a\":1}, {\"b\":2}", ",", 0, JsonOperationError.TrailingGarbage)]
		[TestCase("1 abc", "abc", 0, JsonOperationError.TrailingGarbage)]
		[TestCase("12a", "12a", 2, JsonOperationError.TrailingGarbage)]
		// Inside strings: the quotes that open and close them, past the escaped ones
		[TestCase("[\"ab\\qcd\", 1]", "\"ab\\qcd\"", 4, JsonOperationError.InvalidEscapeCharacter)]
		[TestCase("[\"\\\"\\\\\\\"\\q\\\"\"]", "\"\\\"\\\\\\\"\\q\\\"\"", 8, JsonOperationError.InvalidEscapeCharacter)]
		[TestCase("[\"\\\\\", \"\\u12G4\"]", "\"\\u12G4\"", 5, JsonOperationError.InvalidUnicodeEscapeCharacter)]
		[TestCase("[\"\\u1\"]  ", "\"\\u1\"", 4, JsonOperationError.InvalidUnicodeEscapeCharacter)]
		[TestCase("[\"a\nb\"]", "\"a\nb\"", 2, JsonOperationError.UnescapedControlCharacter)]
		[TestCase("{\"k\\x\": 1}", "\"k\\x\"", 3, JsonOperationError.InvalidEscapeCharacter)]
		public void Structural_Token(string json, string token, int errorAt, JsonOperationError code)
		{
			AssertToken(null, json, token, errorAt, code);
		}

		[TestCase("{ \"n\": #number(max: 64) }", "{\"n\": 128}", "128", 0, JsonOperationError.WholeNumberIsTooLarge)]
		[TestCase("[ #number(min: 0) ]", "[1,-7]", "-7", 0, JsonOperationError.WholeNumberIsTooSmall)]
		[TestCase("#number(max: 5)", "6", "6", 0, JsonOperationError.WholeNumberIsTooLarge)]
		[TestCase("[ #decimal(max: 1) ]", "[ 1.25e3 ]", "1.25e3", 0, JsonOperationError.DecimalNumberIsTooLarge)]
		[TestCase("[ #decimal(min: 1) ]", "[-0.5]", "-0.5", 0, JsonOperationError.DecimalNumberIsTooSmall)]
		[TestCase("[ #decimal ]", "[1e999]", "1e999", 0, JsonOperationError.DecimalNumberIsOutOfBounds)]
		[TestCase("[ #decimal ]", "[-1e]", "-1e", 3, JsonOperationError.MissingExponentDigits)]
		[TestCase("[ #decimal ]", "[1e+x]", "1e+x", 3, JsonOperationError.MissingExponentDigits)]
		[TestCase("[ #decimal ]", "[1.5.2]", "1.5.2", 3, JsonOperationError.InvalidArrayContinuation)]
		[TestCase("[ #decimal ]", "[1e5.2]", "1e5.2", 3, JsonOperationError.InvalidArrayContinuation)]
		// Valid JSON, but no whole number that fits
		[TestCase("[ #number ]", "[1.5]", "1.5", 0, JsonOperationError.ExpectedWholeNumber)]
		[TestCase("[ #number ]", "[7, -10.0, 8]", "-10.0", 0, JsonOperationError.ExpectedWholeNumber)]
		[TestCase("{ \"a\": #number(max: 5) }", "{\"a\": 1E2}", "1E2", 0, JsonOperationError.ExpectedWholeNumber)]
		[TestCase("#number", "0.5", "0.5", 0, JsonOperationError.ExpectedWholeNumber)]
		[TestCase("[ #number ]", "[5x]", "5x", 1, JsonOperationError.InvalidArrayContinuation)]
		[TestCase("[ #number ]", "[5 .0]", ".0", 0, JsonOperationError.InvalidArrayContinuation)]
		[TestCase("[ #number ]", "[9223372036854775808]", "9223372036854775808", 0, JsonOperationError.WholeNumberIsOutOfBounds)]
		[TestCase("[ #number ]", "[-9223372036854775809]", "-9223372036854775809", 0, JsonOperationError.WholeNumberIsOutOfBounds)]
		[TestCase("{ \"a\": #number }", "{\"a\": 1234567890123456789012345}", "1234567890123456789012345", 0, JsonOperationError.WholeNumberIsOutOfBounds)]
		[TestCase("#number", "100000000000000000000", "100000000000000000000", 0, JsonOperationError.WholeNumberIsOutOfBounds)]
		[TestCase("[ #number ]", "[01]", "01", 1, JsonOperationError.LeadingZero)]
		[TestCase("[ #number ]", "[-007]", "-007", 2, JsonOperationError.LeadingZero)]
		[TestCase("[ #number ]", "[00000000000000000000000001]", "00000000000000000000000001", 1, JsonOperationError.LeadingZero)]
		[TestCase("[ #string ]", "[\"a\", \"\"]", "\"\"", 0, JsonOperationError.StringIsEmpty)]
		[TestCase("[ #string(max: 2) ]", "[\"a\\nb\"]", "\"a\\nb\"", 0, JsonOperationError.StringLengthOutOfRange)]
		[TestCase("[ #number ]", "[\"16\"]", "\"16\"", 0, JsonOperationError.ValueIsNotANumber)]
		[TestCase("[ #number ]", "[{\"a\": 1}]", "{", 0, JsonOperationError.ValueIsNotANumber)]
		[TestCase("[ #string ]", "[true]", "true", 0, JsonOperationError.ValueIsNotAString)]
		[TestCase("[ #bool ]", "[tru]", "tru", 0, JsonOperationError.InvalidBooleanLiteral)]
		[TestCase("[ #nullable #bool ]", "[nil]", "nil", 0, JsonOperationError.InvalidNullLiteral)]
		[TestCase("{ \"a\": #number }", "{\"a\":1, \"b\":2}", "\"b\"", 0, JsonOperationError.UndeclaredObjectKey)]
		[TestCase("{ \"a\": #number }", "{\"b \\\" c\":2}", "\"b \\\" c\"", 0, JsonOperationError.UndeclaredObjectKey)]
		[TestCase("[ {} ]", "[{ \"b\":2}]", "\"b\"", 0, JsonOperationError.UndeclaredObjectKey)]
		[TestCase("{ \"a\": #number }", "{\"a\":1, \"a\":2}", "\"a\"", 0, JsonOperationError.DuplicateObjectKey)]
		public void Schema_Token(string schemaText, string json, string token, int errorAt, JsonOperationError code)
		{
			AssertToken(schemaText, json, token, errorAt, code);
		}

		// The end of the input is no token, unless a string is still open there
		[TestCase("", 0)]
		[TestCase("[1,", 0)]
		[TestCase("{\"a\"", 0)]
		[TestCase("{\"a\":1,", 0)]
		[TestCase("{\"a\":\"x\",", 0)]
		[TestCase("{\"a\":", 0)]
		[TestCase("[\"abc", 4)]
		[TestCase("[\"a\", \"b,", 3)]
		[TestCase("[\"ab\\", 4)]
		[TestCase("[\"ab\\\"", 5)]
		[TestCase("[\"ab\\u12", 7)]
		[TestCase("{\"a\":1,\"b,", 3)]
		[TestCase("-", 1)]
		[TestCase("[1.", 2)]
		public void EndOfInput_HasOnlyAnOpenToken(string json, int length)
		{
			foreach (var schemaText in new[] { null, "#flexible {}", "[ #string ]", "{ \"a\": #number, \"b\": #number }" })
			{
				var context = $"{json} against {schemaText}";
				var (utf8, utf16) = (ValidateUtf8(schemaText, json), ValidateUtf16(schemaText, json));

				// Against a schema the first error can be another one
				if (schemaText != null && utf8.CharacterIndex < json.Length && utf8.ErrorCode != JsonOperationError.UnexpectedEndWhileParsingString)
					continue;

				Assert.AreNotEqual(JsonOperationError.None, utf8.ErrorCode, context);
				Assert.AreEqual(length, utf8.TokenLength, context + utf8.ErrorCode);
				Assert.AreEqual(json.Substring(json.Length - length), utf16.GetToken(json).ToString(), context);
			}
		}

		[Test]
		public void Token_AfterAByteOrderMark_StartsAfterIt()
		{
			foreach (var json in new[] { "\uFEFFx", "\uFEFF12.", "\uFEFF" + "x" + new string(' ', TwoStagePadding) })
			{
				var token = json.Trim('\uFEFF', ' ');

				Assert.AreEqual(token, ValidateUtf16(null, json).GetToken(json).ToString());
				Assert.AreEqual(token, Encoding.UTF8.GetString(ValidateUtf8(null, json).GetToken(Encoding.UTF8.GetBytes(json))));
			}
		}

		// Past 65534 units the length only says "at least", and the slice is still the whole token
		[TestCase(65532, 65534)]
		[TestCase(65533, 65535)]
		[TestCase(65534, 65535)]
		[TestCase(200000, 65535)]
		public void LongToken(int letters, int tokenLength)
		{
			var token = "\"" + new string('a', letters) + "\"";
			var wrongType = $"[{token}, 1]";
			var result = ValidateUtf8("[ #number ]", wrongType);

			Assert.AreEqual(tokenLength, result.TokenLength);
			Assert.AreEqual(token, Encoding.UTF8.GetString(result.GetToken(Encoding.UTF8.GetBytes(wrongType))));

			var badEnd = "[\"" + new string('a', letters) + "\\q\"]";
			result = ValidateUtf16(null, badEnd);

			Assert.AreEqual(1, result.TokenStart);
			Assert.AreEqual(letters + 3, result.CharacterIndex);
			Assert.AreEqual(badEnd.Substring(1, letters + 4), result.GetToken(badEnd).ToString());

			var message = result.ToFixedString(badEnd).ToString();
			StringAssert.EndsWith(": ..." + new string('a', 61) + "\\q\"", message);
		}

		[Test]
		public void GetToken_WithAnotherInput_StaysInside()
		{
			var result = ValidateUtf8("[ #number ]", "[1, 2, \"some text\"]");

			foreach (var other in new[] { "", "[", "[1, 2, \"so" })
			{
				Assert.LessOrEqual(result.GetToken(Encoding.UTF8.GetBytes(other)).Length, other.Length);
				Assert.LessOrEqual(result.GetToken(other).Length, other.Length);
				Assert.IsFalse(result.ToFixedString(other).IsEmpty);
			}

			Assert.AreEqual(0, JsonOperationResult.Succeeded.GetToken("[1]").Length);
		}

		#endregion

		#region Against a reference

		// Splits the text from its start, where the package walks back from the error
		private static List<(int Start, int End)> Split(string text)
		{
			var tokens = new List<(int, int)>();
			var i = text.Length > 0 && text[0] == '\uFEFF' ? 1 : 0;

			while (i < text.Length)
			{
				var start = i;

				if (" \t\r\n".IndexOf(text[i]) >= 0)
				{
					i++;
					continue;
				}

				if (text[i] == '"')
				{
					for (i++; i < text.Length && text[i] != '"'; i++)
						if (text[i] == '\\')
							i++;

					i = Math.Min(i + 1, text.Length);
				}
				else if ("{}[],:".IndexOf(text[i]) >= 0)
					i++;
				else
					while (i < text.Length && " \t\r\n\"{}[],:".IndexOf(text[i]) < 0)
						i++;

				tokens.Add((start, i));
			}

			return tokens;
		}

		[Test]
		public void EveryToken_IsOneOfTheText()
		{
			var schemas = new[]
			{
				null, "#flexible {}", "[ #number(min: 0, max: 50) ]", "{ \"a\": #string(min: 2, max: 4), #optional \"b\": [ #decimal(max: 9) ] }"
			};
			var pieces = new[]
			{
				"{", "}", "[", "]", ",", ":", " ", "\n", "\"a\"", "\"b\"", "\"\"", "\"x\\\"y\"", "\"\\\\\"", "\"\\q\"", "\"\\u12\"", "\"\\uD800\"",
				"\"\u0416\"", "\"\t\"", "\"", "\\", "0", "12", "-3", "4.5", "1e999", "7.", "01", "-", "true", "null", "tru", "x", "\u0416"
			};
			var random = new Random(24122026);
			var withToken = 0;
			var codes = new HashSet<JsonOperationError>();

			for (var n = 0; n < 40000; n++)
			{
				// Mostly valid at the start, so that errors come at every depth
				var text = new StringBuilder(new[] { "", "[", "[1,", "{\"a\":", "{\"a\":\"abc\",\"b\":[1,", "[\"\\\"\"," }[random.Next(6)]);

				for (var count = random.Next(1, 6); count > 0; count--)
					text.Append(pieces[random.Next(pieces.Length)]);

				if (random.Next(2) == 0)
					text.Append(' ', TwoStagePadding);

				var json = text.ToString();
				var schemaText = schemas[random.Next(schemas.Length)];
				var result = ValidateUtf16(schemaText, json);

				AssertSameInUtf8(schemaText, json, result);
				codes.Add(result.ErrorCode);

				if (result.TokenLength == 0)
				{
					Assert.IsTrue(result.ErrorCode is JsonOperationError.None or JsonOperationError.EmptyStream or
						              JsonOperationError.MissingRequiredFields || result.CharacterIndex >= json.TrimEnd().Length,
						$"{json}: no token for {result.ErrorCode} at {result.CharacterIndex}");
					continue;
				}

				withToken++;
				var token = (result.TokenStart, result.TokenStart + result.TokenLength);
				Assert.IsTrue(Split(json).Contains(token), $"{json}: {result.ErrorCode} at {result.CharacterIndex}, token {token}");
				Assert.IsTrue(result.CharacterIndex >= token.Item1 && result.CharacterIndex <= token.Item2, json);
			}

			Assert.Greater(withToken, 20000);
			Assert.Greater(codes.Count, 25, string.Join(", ", codes));
		}

		private static void AssertSameInUtf8(string schemaText, string json, in JsonOperationResult utf16)
		{
			var utf8 = ValidateUtf8(schemaText, json);
			var bytes = Encoding.UTF8.GetBytes(json);

			// Fewer than 5 units after "\u" are reported as the end of the input, and UTF-8 has more units
			if (utf16.ErrorCode == JsonOperationError.UnexpectedEndWhileParsingString &&
			    utf8.ErrorCode == JsonOperationError.InvalidUnicodeEscapeCharacter)
				return;

			Assert.AreEqual(utf16.ErrorCode, utf8.ErrorCode, json);
			Assert.AreEqual(Encoding.UTF8.GetByteCount(json.Substring(0, utf16.TokenStart)), utf8.TokenStart, json);
			Assert.AreEqual(utf16.GetToken(json).ToString(), Encoding.UTF8.GetString(utf8.GetToken(bytes)), json);
			Assert.AreEqual(utf16.ToFixedString(json, false).ToString().Split('(')[0], utf8.ToFixedString(bytes, false).ToString().Split('(')[0], json);
		}

		#endregion

		#region Messages

		[TestCase("{ \"maxPlayers\": #number(max: 64) }", "{\n\t\"maxPlayers\": 128\n}",
			"Error while parsing number: Whole number must be less than or equal to 64. (2:16): 128")]
		[TestCase("[ #number ]", "[5.0]", "Error while parsing number: Expected a whole number, without a fraction or an exponent. (1:2): 5.0")]
		[TestCase("[ #number ]", "[9223372036854775808]", "Error while parsing number: Whole number doesn't fit in 64 bits. (1:2): 9223372036854775808")]
		[TestCase("[ #number(min: 0, max: 18446744073709551615) ]", "[18446744073709551616]", "Error while parsing number: Whole number doesn't fit in 64 bits. (1:2): 18446744073709551616")]
		[TestCase("[ #number(min: 0, max: 18446744073709551614) ]", "[18446744073709551615]",
			"Error while parsing number: Whole number must be less than or equal to 18446744073709551614. (1:2): 18446744073709551615")]
		[TestCase("[ #number(min: 9223372036854775808, max: 18446744073709551615) ]", "[17]",
			"Error while parsing number: Whole number must be greater than or equal to 9223372036854775808. (1:2): 17")]
		[TestCase("[ #number(min: 0, max: 18446744073709551615) ]", "[-5]", "Error while parsing number: Whole number must be greater than or equal to 0. (1:2): -5")]
		[TestCase("[ #number(min: 0, max: 18446744073709551615) ]", "[5.0]", "Error while parsing number: Expected a whole number, without a fraction or an exponent. (1:2): 5.0")]
		// A float would round these limits
		[TestCase("#decimal(max: 16777217)", "20000000", "Error while parsing number: Decimal number must be less than or equal to 16777217. (1:1): 20000000")]
		[TestCase("#decimal(min: -9007199254740991)", "-1e16", "Error while parsing number: Decimal number must be greater than or equal to -9007199254740991. (1:1): -1e16")]
		[TestCase("#decimal(max: 0.5)", "1", "Error while parsing number: Decimal number must be less than or equal to 0.5. (1:1): 1")]
		[TestCase("#decimal(min: 0)", "-1", "Error while parsing number: Decimal number must be greater than or equal to 0. (1:1): -1")]
		[TestCase(null, "[1, 12.x]", "Error while parsing number: Missing digits after decimal point. (1:8): 12.x")]
		[TestCase("[ #bool ]", "[tru]", "Invalid literal value: Must be 'true' or 'false'. (1:2): tru")]
		// One character is in the message already
		[TestCase(null, "[1 }", "Error while parsing array: Found invalid symbol '}' (U+007D), expected ',' or ']'. (1:4)")]
		[TestCase("[ #number ]", "[{}]", "Error while parsing value by schema: Expected 'Number' value. (1:2): {")]
		[TestCase(null, "[1,", "Reached end of stream while parsing value. (1:4)")]
		// The whole character, also where it takes several units
		[TestCase(null, "[\u0416]", "Error while parsing value: Found invalid symbol '\u0416' (U+0416). (1:2)")]
		[TestCase(null, "[1\U0001F600]", "Error while parsing array: Found invalid symbol '\U0001F600' (U+1F600), expected ',' or ']'. (1:3): 1\U0001F600")]
		[TestCase(null, "{\"a\"", "Error while parsing object: Expected ':', got 'end of input'. (1:5)")]
		// Characters that look like a comma, a space or nothing
		[TestCase(null, "[1\u201A2]", "Error while parsing array: Found invalid symbol '\u201A' (U+201A), expected ',' or ']'. (1:3): 1\u201A2")]
		[TestCase(null, "[\u00A0]", "Error while parsing value: Found invalid symbol '\u00A0' (U+00A0). (1:2)")]
		[TestCase(null, "[\u200B]", "Error while parsing value: Found invalid symbol '\u200B' (U+200B). (1:2)")]
		[TestCase(null, "[\0]", "Error while parsing value: Found invalid symbol '\\u0000' (U+0000). (1:2)")]
		// Never more than one line
		[TestCase("[ #number ]", "[\"a\r\n\t\u0001\u0085\"]", null)]
		public void Message_ShowsTheToken(string schemaText, string json, string message)
		{
			message ??= "Error while parsing value by schema: Expected 'Number' value. (1:2): \"a\\r\\n\\t\\u0001\\u0085\"";

			Assert.AreEqual(message, ValidateUtf16(schemaText, json).ToFixedString(json).ToString());

			var bytes = Encoding.UTF8.GetBytes(json);
			var result = ValidateUtf8(schemaText, json);
			Assert.AreEqual(message, result.ToFixedString(bytes).ToString());

			// Without the token it ends with the position
			var position = message.IndexOf("): ", StringComparison.Ordinal);
			Assert.AreEqual(position < 0 ? message : message.Substring(0, position + 1), result.ToFixedString(bytes, false).ToString());
		}

		[Test]
		public void Message_CutsALongTokenAroundTheError()
		{
			var start = "[\"" + new string('a', 100) + new string('b', 100) + "\"]";
			StringAssert.EndsWith("(1:2): \"" + new string('a', 63) + "...", ValidateUtf16("[ #number ]", start).ToFixedString(start).ToString());

			var middle = "[\"" + new string('a', 100) + "\\q" + new string('b', 100) + "\"]";
			StringAssert.EndsWith("(1:104): ..." + new string('a', 31) + "\\q" + new string('b', 31) + "...",
				ValidateUtf16(null, middle).ToFixedString(middle).ToString());
		}

		// Cut between characters, and always valid text itself
		[TestCase("\u0416")]
		[TestCase("\u4E2D")]
		[TestCase("\U0001F600")]
		[TestCase("a\U0001F600")]
		public void Message_KeepsCharactersWhole(string character)
		{
			for (var count = 1; count < 80; count++)
			{
				var json = "[\"" + string.Concat(Enumerable.Repeat(character, count)) + "\\q" + string.Concat(Enumerable.Repeat(character, count)) + "\"]";
				var utf8 = ValidateUtf8(null, json).ToFixedString(Encoding.UTF8.GetBytes(json)).ToString();
				var utf16 = ValidateUtf16(null, json).ToFixedString(json).ToString();

				foreach (var message in new[] { utf8, utf16 })
				{
					var shown = message.Substring(message.IndexOf("): ", StringComparison.Ordinal) + 3);

					StringAssert.Contains("\\q", shown);
					Assert.AreEqual("", shown.Replace(character, "").Replace("\U0001F600", "").Replace("...", "").Replace("\\q", "").Trim('"', 'a'), json);
				}
			}
		}

		[Test]
		public void Message_ShowsWhatIsNoText()
		{
			var bytes = new byte[] { (byte)'[', (byte)'"', 0xC3, 0xA9, 0xFF, 0xE2, 0x82, (byte)'"', (byte)']' };
			var result = Utf8(null, bytes);

			Assert.AreEqual(JsonOperationError.InvalidUtf8Sequence, result.ErrorCode);
			StringAssert.EndsWith("(1:5): \"\u00E9\\xFF\\xE2\\x82\"", result.ToFixedString(bytes).ToString());

			var text = "[\"\uD83D\uDE00" + (char)0xD83D + "\"]";
			StringAssert.EndsWith("(1:5): \"\U0001F600\\uD83D\"", ValidateUtf16(null, text).ToFixedString(text).ToString());
		}

		[Test]
		public void ToString_NeedsNoInput()
		{
			Assert.AreEqual("Success", JsonOperationResult.Succeeded.ToString());
			Assert.AreEqual("Success", JsonOperationResult.Succeeded.ToString("[1]"));
			Assert.IsTrue(JsonOperationResult.Succeeded.ToFixedString("[1]").IsEmpty);

			const string json = "[1, 128]";
			var result = ValidateUtf16("[ #number(max: 64) ]", json);
			const string message = "Error while parsing number: Whole number must be less than or equal to 64.";

			Assert.AreEqual(message + " (index 4)", result.ToString());
			Assert.AreEqual(message + " (index 4)", $"{result}");
			Assert.AreEqual(message + " (1:5): 128", result.ToString(json));
			Assert.AreEqual(message + " (1:5)", result.ToString(json, false));
			Assert.AreEqual(message + " (1:5): 128", result.ToString(Encoding.UTF8.GetBytes(json)));

			// One unit is all there is without the input: enough for UTF-16, not for UTF-8
			StringAssert.EndsWith("symbol 'x' (U+0078). (index 1)", ValidateUtf8(null, "[x]").ToString());
			StringAssert.EndsWith("symbol '\u0416' (U+0416). (index 1)", ValidateUtf16(null, "[\u0416]").ToString());
			StringAssert.EndsWith("symbol '\\xD0'. (index 1)", ValidateUtf8(null, "[\u0416]").ToString());

			JsonOperationResult.DuplicateAnchorDeclaration(43, 5, out result);
			Assert.AreEqual("Error while parsing schema: Duplicate anchor declaration. (index 43)", result.ToString());
		}

		// Every code has a message, and none of them is cut or left open
		[Test]
		public unsafe void ToString_CoversEveryCode()
		{
			foreach (JsonOperationError code in Enum.GetValues(typeof(JsonOperationError)))
			{
				if (code == JsonOperationError.None)
					continue;

				JsonOperationResult.InvalidContext(out var result);
				*(JsonOperationError*)&result = code;

				StringAssert.IsMatch(@"^[A-Z].*[^ ]\. \(index 0\)$", result.ToString(), code.ToString());
				StringAssert.DoesNotContain("Undefined", result.ToString());
			}
		}

		[Test]
		public void Message_GivesTheValueOfAByteThatIsNoText()
		{
			var bytes = new byte[] { (byte)'[', 0xFF, (byte)']' };
			var result = Utf8(null, bytes);

			Assert.AreEqual("Error while parsing value: Found invalid symbol '\\xFF' (0xFF). (1:2)", result.ToString(bytes));
		}

		// The parts have fixed sizes that add up to less than the 509 bytes there are: see JsonErrorToken.ShownBytes
		[Test]
		public unsafe void Message_PartsStayWithinTheirSizes()
		{
			var longest = 0;

			// All escapes, the widest characters, and an error in the middle of each
			foreach (var character in new[] { "\u0001", "\U0001F600", "\u4E2D", "a", "\u0085" })
			{
				var json = "[\"" + string.Concat(Enumerable.Repeat(character, 150)) + "\\q" + string.Concat(Enumerable.Repeat(character, 150)) + "\"]";

				foreach (JsonOperationError code in Enum.GetValues(typeof(JsonOperationError)))
				{
					if (code == JsonOperationError.None)
						continue;

					// Any code, with the largest values its message can have
					var result = ValidateUtf16("[ #number ]", json);
					*(JsonOperationError*)&result = code;
					((ulong*)&result)[1] = code is JsonOperationError.StringLengthOutOfRange or JsonOperationError.MissingRequiredFields or
						JsonOperationError.WholeNumberIsTooSmall or JsonOperationError.WholeNumberIsTooLarge or
						JsonOperationError.UnsignedNumberIsTooSmall or JsonOperationError.UnsignedNumberIsTooLarge ? 0x8000_0000_FFFF_FFFFul : 0xFFFFul;

					var without = result.ToFixedString(json, false).Length;
					var with = result.ToFixedString(json).Length;

					Assert.LessOrEqual(with - without, JsonErrorToken<Utf16CodeUnits>.ShownBytes + 2, code.ToString());
					longest = Math.Max(longest, with);
				}
			}

			Assert.LessOrEqual(longest, 125 + 96 + 256 + 26);
			Assert.Less(125 + 96 + 256 + 26, FixedString512Bytes.UTF8MaxLengthInBytes);
		}

		#endregion

		#region Schema text

		[TestCase("{ \"a\": #anchor(Point) #bool, \"b\": #anchor(Point) #bool }", "Point", "Duplicate anchor declaration 'Point'. (1:43)")]
		[TestCase("[ #ref(Missing) ]", "Missing", "Found unresolved reference 'Missing'. (1:8)")]
		[TestCase("{ \"a\": #typo }", "#typo", "Invalid declaration token. (1:9): #typo")]
		[TestCase("{ \"a\": 5 }", "5", "Invalid declaration token. (1:8): 5")]
		[TestCase("{ \"a\": \"string\" }", "\"string\"", "Invalid declaration token. (1:8): \"string\"")]
		[TestCase("{ #option \"a\": #bool }", "#option", "(1:4): #option")]
		[TestCase("#boolean", "#boolean", "(1:6): #boolean")]
		[TestCase("[ #unique [ [ #bool ] ] ]", "#unique", "string of objects. (1:3): #unique")]
		[TestCase("{ \"a\": #bool, \"a\": #bool }", "\"a\"", "already declares the key. (1:15): \"a\"")]
		[TestCase("[ #number(min: 5, max: 4) ]", "(min: 5, max: 4)", "(1:10): (min: 5, max: 4)")]
		[TestCase("[ #string(min: 5, max: 4) ]", "(min: 5, max: 4)", "(1:10): (min: 5, max: 4)")]
		[TestCase("#number(min: 1.5)", "1.5", "(1:15): 1.5")]
		[TestCase("#number(max: x)", "x", "(1:14): x")]
		[TestCase("#number(limit: 5)", "limit", "(1:9): limit")]
		[TestCase("#decimal(max: 1e999)", "1e999", "(1:15): 1e999")]
		[TestCase("#string(max: 99999999999)", "99999999999", ": 99999999999")]
		[TestCase("[ #bool", "", "(1:8)")]
		[TestCase("[ #null ]", "#null", "and '#null' isn't a type. (1:3): #null")]
		[TestCase("[ #nullable #any ]", "#any", "and '#null' isn't a type. (1:13): #any")]
		public void SchemaText_Token(string schemaText, string token, string messageEnd)
		{
			var context = new NativeJsonSchema.ImportContext(32, 256, Allocator.TempJob);

			try
			{
				var bytes = Encoding.UTF8.GetBytes(schemaText);
				using var text = new NativeArray<byte>(bytes, Allocator.TempJob);
				NativeJsonSchema.Traverse(text, ref context);
				var result = context.OperationResult.Value;

				Assert.AreEqual(token, Encoding.UTF8.GetString(result.GetToken(bytes)), result.ErrorCode.ToString());
				StringAssert.EndsWith(messageEnd, result.ToFixedString(bytes).ToString());
			}
			finally
			{
				context.Dispose();
			}
		}

		#endregion

		private static void AssertToken(string schemaText, string json, string token, int errorAt, JsonOperationError code)
		{
			foreach (var padding in new[] { 0, TwoStagePadding })
			{
				var padded = json + new string(' ', padding);

				foreach (var isUtf16 in new[] { false, true })
				{
					var result = isUtf16 ? ValidateUtf16(schemaText, padded) : ValidateUtf8(schemaText, padded);
					var actual = isUtf16 ? result.GetToken(padded).ToString() : Encoding.UTF8.GetString(result.GetToken(Encoding.UTF8.GetBytes(padded)));

					Assert.AreEqual(code, result.ErrorCode);
					Assert.AreEqual(token, actual);
					Assert.AreEqual(token.Length, result.TokenLength);
					Assert.AreEqual(errorAt, result.CharacterIndex - result.TokenStart);
				}
			}
		}

		private static readonly Dictionary<string, NativeJsonSchema> Schemas = new();

		[OneTimeTearDown]
		public void DisposeSchemas()
		{
			foreach (var schema in Schemas.Values)
				schema.Dispose();

			Schemas.Clear();
		}

		private static JsonSchemaView ViewOf(string schemaText)
		{
			if (Schemas.TryGetValue(schemaText, out var schema) == false)
				Schemas[schemaText] = schema = TestUtils.CompileSchema(schemaText);

			return schema.AsView();
		}

		private static JsonOperationResult ValidateUtf8(string schemaText, string json) => Utf8(schemaText, Encoding.UTF8.GetBytes(json));

		private static JsonOperationResult Utf8(string schemaText, byte[] json)
		{
			var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);
			JsonOperationResult result;

			if (schemaText == null)
				JsonValidator.ValidateUtf8(json, JsonValidationOptions.None, ref context, out result);
			else
				JsonValidator.ValidateSchemaUtf8(json, ViewOf(schemaText), JsonValidationOptions.None, ref context, out result);

			context.Dispose();
			return result;
		}

		private static JsonOperationResult ValidateUtf16(string schemaText, string json)
		{
			var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);
			JsonOperationResult result;

			if (schemaText == null)
				JsonValidator.ValidateUtf16(json, JsonValidationOptions.None, ref context, out result);
			else
				JsonValidator.ValidateSchemaUtf16(json, ViewOf(schemaText), JsonValidationOptions.None, ref context, out result);

			context.Dispose();
			return result;
		}
	}
}
