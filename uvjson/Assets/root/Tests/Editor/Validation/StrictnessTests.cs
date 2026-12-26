using System.Collections.Generic;
using System.Globalization;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Saesentsessis.Json.Schema.Validation.Core;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Saesentsessis.Json.Schema.Validation.Core.Validators;
using Unity.Collections;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// RFC 8259 strictness (step 4g): control characters and multi-unit characters in strings, surrogate escapes, any
	/// root value and the byte-order mark. Each case runs through the entry point (two-stage, Burst) and through the
	/// step 3 validators (managed), which must report the same code, position and metadata.
	/// </summary>
	public unsafe class StrictnessTests
	{
		// UTF-8 inputs: "\xNN" is a raw byte, everything else is ASCII as written (JSON escapes stay literal)
		[TestCase(@"[""a\x01b""]", JsonOperationError.UnescapedControlCharacter, 3, 0x01)]
		[TestCase("[\"\t\"]", JsonOperationError.UnescapedControlCharacter, 2, 0x09)]
		[TestCase("[\"a\nb\"]", JsonOperationError.UnescapedControlCharacter, 3, 0x0A)]
		[TestCase(@"[""\x1F""]", JsonOperationError.UnescapedControlCharacter, 2, 0x1F)]
		[TestCase(@"[""\x00""]", JsonOperationError.UnescapedControlCharacter, 2, 0x00)]
		[TestCase("{\"k\r\": 1}", JsonOperationError.UnescapedControlCharacter, 3, 0x0D)]
		[TestCase(@"[""\xC3\xA9 \xE2\x82\xAC \xF0\x9F\x98\x80 \xF4\x8F\xBF\xBF""]", JsonOperationError.None, 0, 0)]
		[TestCase(@"[""\x80""]", JsonOperationError.InvalidUtf8Sequence, 2, 0x80)]
		[TestCase(@"[""\xBF""]", JsonOperationError.InvalidUtf8Sequence, 2, 0xBF)]
		[TestCase(@"[""\xC0\x80""]", JsonOperationError.InvalidUtf8Sequence, 2, 0xC0)]
		[TestCase(@"[""\xC1\xBF""]", JsonOperationError.InvalidUtf8Sequence, 2, 0xC1)]
		[TestCase(@"[""\xE0\x80\x80""]", JsonOperationError.InvalidUtf8Sequence, 2, 0xE0)]
		[TestCase(@"[""\xE0\x9F\xBF""]", JsonOperationError.InvalidUtf8Sequence, 2, 0xE0)]
		[TestCase(@"[""\xED\xA0\x80""]", JsonOperationError.InvalidUtf8Sequence, 2, 0xED)]
		[TestCase(@"[""\xED\x9F\xBF""]", JsonOperationError.None, 0, 0)]
		[TestCase(@"[""\xF0\x8F\xBF\xBF""]", JsonOperationError.InvalidUtf8Sequence, 2, 0xF0)]
		[TestCase(@"[""\xF4\x90\x80\x80""]", JsonOperationError.InvalidUtf8Sequence, 2, 0xF4)]
		[TestCase(@"[""\xF5\x80\x80\x80""]", JsonOperationError.InvalidUtf8Sequence, 2, 0xF5)]
		[TestCase(@"[""\xFF""]", JsonOperationError.InvalidUtf8Sequence, 2, 0xFF)]
		[TestCase(@"[""a\xC3""]", JsonOperationError.InvalidUtf8Sequence, 3, 0xC3)]
		[TestCase(@"[""\xE2\x82x""]", JsonOperationError.InvalidUtf8Sequence, 2, 0xE2)]
		[TestCase(@"[""\xE2\x82\xAC\xFF""]", JsonOperationError.InvalidUtf8Sequence, 5, 0xFF)]
		[TestCase(@"[""\xE2\x82", JsonOperationError.UnexpectedEndWhileParsingString, 4, 0)]
		[TestCase(@"{""\xC3\xA9"": 1}", JsonOperationError.None, 0, 0)]
		[TestCase(@"{""\xC3"": 1}", JsonOperationError.InvalidUtf8Sequence, 2, 0xC3)]
		// Surrogate escapes
		[TestCase(@"[""\x5CuD83D\x5CuDE00""]", JsonOperationError.None, 0, 0)]
		[TestCase(@"[""\x5Cud83d\x5Cude00""]", JsonOperationError.None, 0, 0)]
		[TestCase(@"[""\x5CuD83D""]", JsonOperationError.LoneSurrogateEscape, 2, 0xD83D)]
		[TestCase(@"[""\x5CuDE00""]", JsonOperationError.LoneSurrogateEscape, 2, 0xDE00)]
		[TestCase(@"[""ab\x5CuDBFF x""]", JsonOperationError.LoneSurrogateEscape, 4, 0xDBFF)]
		[TestCase(@"[""\x5CuD83D\x5Cn""]", JsonOperationError.LoneSurrogateEscape, 2, 0xD83D)]
		[TestCase(@"[""\x5CuD83D\x5Cu0041""]", JsonOperationError.LoneSurrogateEscape, 2, 0xD83D)]
		[TestCase(@"[""\x5CuD83D\x5CuD83D""]", JsonOperationError.LoneSurrogateEscape, 2, 0xD83D)]
		[TestCase(@"[""\x5CuD83D\x5CuDG00""]", JsonOperationError.InvalidUnicodeEscapeCharacter, 11, 0x47)]
		[TestCase(@"[""x\x5CuD83D\", JsonOperationError.UnexpectedEndWhileParsingString, 10, 0)]
		[TestCase(@"[""\x5CuD7FF\x5CuE000""]", JsonOperationError.None, 0, 0)]
		// Any root value
		[TestCase("1", JsonOperationError.None, 0, 0)]
		[TestCase(" \"x\" ", JsonOperationError.None, 0, 0)]
		[TestCase("true", JsonOperationError.None, 0, 0)]
		[TestCase("null", JsonOperationError.None, 0, 0)]
		[TestCase("-0.5e3", JsonOperationError.None, 0, 0)]
		[TestCase("1 2", JsonOperationError.TrailingGarbage, 2, 0)]
		[TestCase("12a", JsonOperationError.TrailingGarbage, 2, 0)]
		[TestCase("x", JsonOperationError.InvalidValueToken, 0, 0x78)]
		[TestCase("-", JsonOperationError.UnexpectedEndAfterMinus, 1, 0)]
		[TestCase("\"abc", JsonOperationError.UnexpectedEndWhileParsingString, 4, 0)]
		// Byte-order mark: skipped at the start only; positions stay relative to the input
		[TestCase(@"\xEF\xBB\xBF{}", JsonOperationError.None, 0, 0)]
		[TestCase(@"\xEF\xBB\xBF 1 ", JsonOperationError.None, 0, 0)]
		[TestCase(@"\xEF\xBB\xBF", JsonOperationError.EmptyStream, 3, 0)]
		[TestCase(@"\xEF\xBB\xBF{", JsonOperationError.UnexpectedEndWhileParsingObject, 4, 0)]
		[TestCase(@" \xEF\xBB\xBF{}", JsonOperationError.InvalidValueToken, 1, 0xEF)]
		[TestCase(@"\xEF\xBB\xBF\xEF\xBB\xBF{}", JsonOperationError.InvalidValueToken, 3, 0xEF)]
		[TestCase(@"\xEF\xBB{}", JsonOperationError.InvalidValueToken, 0, 0xEF)]
		public void Utf8_ReportsTheFirstViolation(string pattern, JsonOperationError code, int index, long metadata)
		{
			var bytes = Bytes(pattern);

			AssertResult(Structural(bytes, null), code, index, metadata, "two-stage UTF-8");
			AssertResult(ReferenceStructural(bytes, null), code, index, metadata, "step 3 UTF-8");

			// Pure ASCII patterns mean the same in UTF-16, with the same positions
			if (IsAscii(bytes))
			{
				var text = Encoding.ASCII.GetString(bytes);

				AssertResult(Structural(null, text), code, index, metadata, "two-stage UTF-16");
				AssertResult(ReferenceStructural(null, text), code, index, metadata, "step 3 UTF-16");
			}
		}

		// UTF-16 inputs: "<XXXX>" is the unit U+XXXX (lone surrogates can't go into test names)
		[TestCase("[\"<D83D><DE00> <DBFF><DFFF>\"]", JsonOperationError.None, 0, 0)]
		[TestCase("[\"<D83D>\"]", JsonOperationError.LoneSurrogate, 2, 0xD83D)]
		[TestCase("[\"<DE00>\"]", JsonOperationError.LoneSurrogate, 2, 0xDE00)]
		[TestCase("[\"ab<DE00><D83D>\"]", JsonOperationError.LoneSurrogate, 4, 0xDE00)]
		[TestCase("[\"<D83D><D83D><DE00>\"]", JsonOperationError.LoneSurrogate, 2, 0xD83D)]
		[TestCase("[\"<D83D>", JsonOperationError.UnexpectedEndWhileParsingString, 3, 0)]
		[TestCase("{\"<D83D><DE00>\": 1}", JsonOperationError.None, 0, 0)]
		[TestCase("[\"<00E9><4E2D><FFFF><0080>\"]", JsonOperationError.None, 0, 0)]
		[TestCase("[\"<0001>\"]", JsonOperationError.UnescapedControlCharacter, 2, 0x01)]
		[TestCase("<FEFF>{}", JsonOperationError.None, 0, 0)]
		[TestCase("<FEFF>", JsonOperationError.EmptyStream, 1, 0)]
		[TestCase(" <FEFF>{}", JsonOperationError.InvalidValueToken, 1, 0xFEFF)]
		public void Utf16_ReportsTheFirstViolation(string pattern, JsonOperationError code, int index, long metadata)
		{
			var text = Units(pattern);

			AssertResult(Structural(null, text), code, index, metadata, "two-stage UTF-16");
			AssertResult(ReferenceStructural(null, text), code, index, metadata, "step 3 UTF-16");
		}

		[TestCase("#string", @"""a\x01""", JsonOperationError.UnescapedControlCharacter, 2, 0x01)]
		[TestCase("#string", @"""\xC0\xAF""", JsonOperationError.InvalidUtf8Sequence, 1, 0xC0)]
		[TestCase("#string", @"""\x5CuDE00""", JsonOperationError.LoneSurrogateEscape, 1, 0xDE00)]
		[TestCase("{ \"a\": #string }", @"\xEF\xBB\xBF{""a"": ""\xC3\xA9""}", JsonOperationError.None, 0, 0)]
		[TestCase("{ \"a\": #string }", @"{""a"": ""x\x09y""}", JsonOperationError.UnescapedControlCharacter, 8, 0x09)]
		[TestCase("#flexible {}", @"{""k\x01"": 1}", JsonOperationError.UnescapedControlCharacter, 3, 0x01)]
		[TestCase("#flexible { \"a\": #number }", @"{""a"": 1, ""\xC3\xA9"": ""\xED\xBF\xBF""}", JsonOperationError.InvalidUtf8Sequence, 16, 0xED)]
		[TestCase("#flexible { \"a\": #number }", @"{""a"": 1, ""\xC0\xAF"": 1}", JsonOperationError.InvalidUtf8Sequence, 10, 0xC0)]
		[TestCase("{ \"a\": #number }", @"{""a"": 1, ""\xC3\xA9"": 1}", JsonOperationError.UndeclaredObjectKey, 9, 0)]
		[TestCase("#flexible {}", @"{""\xC3\xA9"": ""\xED\xBF\xBF""}", JsonOperationError.InvalidUtf8Sequence, 8, 0xED)]
		[TestCase("[ #number ]", @"[1, 2]", JsonOperationError.None, 0, 0)]
		public void Schema_ReportsTheFirstViolation(string schemaText, string pattern, JsonOperationError code, int index,
			long metadata)
		{
			using var schema = TestUtils.CompileSchema(schemaText);
			var view = schema.AsView();
			var bytes = Bytes(pattern);

			var context = JsonValidationContext.ForSchema(view, JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);

			try
			{
				JsonValidator.ValidateSchemaUtf8(bytes, view, JsonValidationOptions.None, ref context, out var actual);
				AssertResult(actual, code, index, metadata, "two-stage schema UTF-8");

				var reference = JsonOperationResult.Succeeded;

				fixed (byte* data = bytes)
					new SchemaValidator<Utf8CodeUnits>(data, bytes.Length, view, JsonValidationOptions.None,
						JsonValidationContext.DefaultMaxDepth, context.Scratch, context.ScratchWords, context.SeenSet, &reference).Run();

				fixed (byte* data = bytes)
					JsonErrorToken<Utf8CodeUnits>.Locate(data, bytes.Length, &reference);

				AssertResult(reference, code, index, metadata, "step 3 schema UTF-8");
			}
			finally
			{
				context.Dispose();
			}
		}

		[Test]
		public void Messages_ShowTheOffendingUnit()
		{
			var cases = new Dictionary<string, string>
			{
				{ @"[""a\x01""]", "U+0001" },
				{ @"[""\xC0\x80""]", "0xC0" },
				{ @"[""\uDE00""]", "\\uDE00" }
			};

			foreach (var (pattern, expected) in cases)
			{
				var bytes = Bytes(pattern);
				var message = Structural(bytes, null).ToFixedString(bytes).ToString();

				StringAssert.Contains(expected, message, pattern);
			}
		}

		#region Helpers

		private static JsonOperationResult Structural(byte[] utf8, string utf16)
		{
			var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);
			JsonOperationResult result;

			if (utf16 == null)
				JsonValidator.ValidateUtf8(utf8, JsonValidationOptions.None, ref context, out result);
			else
				JsonValidator.ValidateUtf16(utf16, JsonValidationOptions.None, ref context, out result);

			context.Dispose();
			return result;
		}

		private static JsonOperationResult ReferenceStructural(byte[] utf8, string utf16)
		{
			var result = JsonOperationResult.Succeeded;

			if (utf16 == null)
			{
				fixed (byte* data = utf8)
					new StructuralValidator<Utf8CodeUnits>(data, utf8.Length, false, JsonValidationContext.DefaultMaxDepth,
						&result).Run();
			}
			else
			{
				fixed (char* data = utf16)
					new StructuralValidator<Utf16CodeUnits>((byte*)data, utf16.Length, false,
						JsonValidationContext.DefaultMaxDepth, &result).Run();
			}

			return result;
		}

		private static void AssertResult(in JsonOperationResult actual, JsonOperationError code, int index, long metadata,
			string what)
		{
			Assert.AreEqual(code, actual.ErrorCode, what);

			if (code == JsonOperationError.None)
				return;

			Assert.AreEqual(index, actual.CharacterIndex, $"{what}: position of {code}");

			if (metadata != 0)
				Assert.AreEqual((uint)metadata, (uint)actual.ErrorMetadata, $"{what}: metadata of {code}");
		}

		/// <summary>The pattern's characters as bytes, with each "\xNN" as one raw byte.</summary>
		private static byte[] Bytes(string pattern)
		{
			var bytes = new List<byte>();

			for (var i = 0; i < pattern.Length; i++)
			{
				if (pattern[i] == '\\' && i + 3 < pattern.Length && pattern[i + 1] == 'x')
				{
					bytes.Add(byte.Parse(pattern.Substring(i + 2, 2), NumberStyles.HexNumber));
					i += 3;
				}
				else
				{
					bytes.Add((byte)pattern[i]);
				}
			}

			return bytes.ToArray();
		}

		/// <summary>The pattern with each "&lt;XXXX&gt;" as the unit U+XXXX.</summary>
		private static string Units(string pattern)
		{
			var builder = new StringBuilder();

			for (var i = 0; i < pattern.Length; i++)
			{
				if (pattern[i] == '<' && i + 5 < pattern.Length && pattern[i + 5] == '>')
				{
					builder.Append((char)ushort.Parse(pattern.Substring(i + 1, 4), NumberStyles.HexNumber));
					i += 5;
				}
				else
				{
					builder.Append(pattern[i]);
				}
			}

			return builder.ToString();
		}

		private static bool IsAscii(byte[] bytes)
		{
			foreach (var b in bytes)
			{
				if (b >= 0x80)
					return false;
			}

			return true;
		}

		#endregion
	}
}
