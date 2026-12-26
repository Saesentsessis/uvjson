using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// Inputs for the differential tests, which hold the two-stage validators to the single-pass ones. Each group is one
	/// schema and the JSON texts to run under it.
	/// </summary>
	internal static class DifferentialInputs
	{
		// Units that break JSON in interesting ways when written over a sample
		private const string Mutations = "\"\\{}[],:-+.0159eEnutfx \t";

		// Covers two 64-unit blocks plus a little: every position within a block, and the step from one to the next
		private const int BoundaryOffsets = 140;

		public const string ExampleInput =
			"{\"Reference\": {}, \"arrays\": {\"withTypedElement\": [1, 2, 3], \"withReference\": [{}, {}]}," +
			" \"boolean\": true, \"nullptr\": null, \"strings\": {\"default\": \"a\", \"canBeEmpty\": \"\", \"clamped\": \"abc\"}," +
			" \"numbers\": {\"wholeNumbers\": {\"default\": -12, \"positive\": 7, \"clamped\": 100}," +
			" \"decimalNumbers\": {\"default\": 1.5e3, \"negative\": -0.25, \"clamped\": 12345.678}}," +
			" \"objects\": {\"flexible\": {\"should_contain_all_required_fields\": false," +
			" \"may_contain_any_additional_fields\": true, \"extra\": [1, \"x\"]}, \"required\": null}}";

		public static readonly string[] NonAsciiAndEscapes =
		{
			"{\"text\": \"Привіт, світ — ünïcødé, 日本語 ✓ 😀\"}",
			"{\"text\": \"\\u0041\\u00e9\\n\\t\\\"\\\\\\/\\b\\f\\r\", \"extra\": \"\\uD83D\\uDE00\"}",
			"{\"text\": \"01234567\\\"89abcdef\\\\0123456789abcdef\\u12340123456789\"}",
			"{\"text\": \"\\u12G4\"}",
			"{\"text\": \"\\q\"}",
			"{\"text\": \"\\u123\"}",
			"{\"text\": \"unterminated 0123456789abcdef"
		};

		/// <summary>Reads a sample input, or returns <see cref="ExampleInput"/> for a null path.</summary>
		public static string ReadSample(string jsonPath) =>
			jsonPath != null ? File.ReadAllText(TestUtils.GetSamplePath(jsonPath)) : ExampleInput;

		/// <summary>
		/// The input itself, about 2000 prefixes spread over it plus every one of the last 64, and about 2000
		/// single-unit mutations cycling through <see cref="Mutations"/>.
		/// </summary>
		public static IEnumerable<string> PrefixesAndMutations(string json)
		{
			yield return json;

			var prefixStep = System.Math.Max(1, json.Length / 2000);

			for (var length = 0; length < json.Length; length += prefixStep)
				yield return json.Substring(0, length);

			for (var length = System.Math.Max(0, json.Length - 64); length < json.Length; length++)
				yield return json.Substring(0, length);

			var builder = new StringBuilder(json);
			var mutationStep = System.Math.Max(1, json.Length / 2000);

			for (var position = 0; position < json.Length; position += mutationStep)
			{
				var original = builder[position];
				builder[position] = Mutations[(position / mutationStep) % Mutations.Length];

				yield return builder.ToString();

				builder[position] = original;
			}
		}

		/// <summary>
		/// Tokens placed at every offset across two 64-unit blocks, so each one straddles a block boundary at some
		/// offset (in UTF-8 bytes and in UTF-16 units alike): escapes, backslash runs, whitespace runs, numbers,
		/// literals, multi-byte characters and structural characters.
		/// </summary>
		public static IEnumerable<(string schema, string json)> BlockBoundaries()
		{
			for (var pad = 0; pad < BoundaryOffsets; pad++)
			{
				var a = new string('a', pad);
				var space = new string(' ', pad);

				// An escaped quote, then an escape of each kind
				yield return ("[ #string ]", $"[\"{a}\\\"b\"]");
				yield return ("[ #string ]", $"[\"{a}\\u00e9\\n\\\\\"]");

				// A multi-byte character (2, 3 and 4 UTF-8 bytes; the last is a surrogate pair in UTF-16)
				yield return ("[ #string ]", $"[\"{a}é日😀\"]");

				// A string that ends at the offset, then the closing bracket after whitespace
				yield return ("[ #string ]", $"[\"{a}\"{space}]");

				// Numbers and literals after a whitespace run
				yield return ("[ #decimal ]", $"[{space}-12345.678e+9, 0.5{space}]");
				yield return ("[ #number ]", $"[{space}-9223372036854775808,{space}9223372036854775807]");
				yield return ("[ #bool ]", $"[{space}true,{space}false]");
				yield return ("[ #any ]", $"[{space}null]");

				// Mixed whitespace and an object key at the offset
				yield return ("#flexible { \"key\": #number }", $"{{{WhitespaceRun(pad)}\"key\"{WhitespaceRun(pad)}:1}}");

				// Truncations at the offset: inside a string, after a backslash, inside a literal
				yield return ("[ #string ]", $"[\"{a}\\");
				yield return ("[ #bool ]", $"[{space}tru");
			}

			// Backslash runs of 1 to 9 at every offset: odd runs escape the closing quote, even runs don't
			for (var run = 1; run <= 9; run++)
			for (var pad = 0; pad < BoundaryOffsets; pad++)
				yield return ("[ #string ]", $"[\"{new string('a', pad)}{new string('\\', run)}\"]");
		}

		private static string WhitespaceRun(int length)
		{
			const string whitespace = " \t\n\r";
			var builder = new StringBuilder(length);

			for (var i = 0; i < length; i++)
				builder.Append(whitespace[i % whitespace.Length]);

			return builder.ToString();
		}
	}
}
