using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// Structural validation against the JSONTestSuite parsing corpus (<c>y_</c> must be accepted, <c>n_</c> rejected,
	/// <c>i_</c> as decided in <see cref="ImplementationDefined"/>), in UTF-8 and, where the file is valid UTF-8, in
	/// UTF-16.
	/// </summary>
	/// <remarks>
	/// The corpus is third-party (MIT) and is not part of the repository or the package: it lives in the git-ignored
	/// <c>External/JSONTestSuite/test_parsing</c> folder at the repository root, found by walking up from the project
	/// folder. Without it the test is ignored. <see cref="KnownGaps"/> lists what the validator gets wrong today; a gap
	/// that gets fixed fails the test until it is removed from the list.
	/// </remarks>
	public class ConformanceTests
	{
		private const string CorpusFolder = "External/JSONTestSuite/test_parsing";

		// The structural validators read up to one 8-byte block past the end
		private const int Padding = 8;

		/// <summary>
		/// Verdicts for the implementation-defined (<c>i_</c>) files: true accepts, false rejects. A file missing here
		/// is undecided: the test reports the current verdict without checking it.
		/// </summary>
		private static readonly Dictionary<string, bool> ImplementationDefined = new()
		{
			// Lone or misordered surrogates, escaped or encoded: rejected (user, 2026-11-29)
			{ "i_object_key_lone_2nd_surrogate.json", false },
			{ "i_string_1st_surrogate_but_2nd_missing.json", false },
			{ "i_string_1st_valid_surrogate_2nd_invalid.json", false },
			{ "i_string_incomplete_surrogate_and_escape_valid.json", false },
			{ "i_string_incomplete_surrogate_pair.json", false },
			{ "i_string_incomplete_surrogates_escape_valid.json", false },
			{ "i_string_invalid_lonely_surrogate.json", false },
			{ "i_string_invalid_surrogate.json", false },
			{ "i_string_inverted_surrogates_U+1D11E.json", false },
			{ "i_string_lone_second_surrogate.json", false },
			{ "i_string_UTF8_surrogate_U+D800.json", false },

			// Invalid UTF-8 (RFC 8259 requires UTF-8), including UTF-16 text read as UTF-8
			{ "i_string_UTF-8_invalid_sequence.json", false },
			{ "i_string_invalid_utf-8.json", false },
			{ "i_string_iso_latin_1.json", false },
			{ "i_string_lone_utf8_continuation_byte.json", false },
			{ "i_string_not_in_unicode_range.json", false },
			{ "i_string_overlong_sequence_2_bytes.json", false },
			{ "i_string_overlong_sequence_6_bytes.json", false },
			{ "i_string_overlong_sequence_6_bytes_null.json", false },
			{ "i_string_truncated-utf-8.json", false },
			{ "i_string_UTF-16LE_with_BOM.json", false },
			{ "i_string_utf16BE_no_BOM.json", false },
			{ "i_string_utf16LE_no_BOM.json", false },

			// Deeper than JsonValidationContext.DefaultMaxDepth
			{ "i_structure_500_nested_arrays.json", false },

			// A byte-order mark at the start is skipped (user, 2026-11-30)
			{ "i_structure_UTF-8_BOM_empty_object.json", true },

			// Grammatically valid numbers outside the 64-bit range: structural validation accepts them, range is the
			// schema's job (user, 2026-11-30)
			{ "i_number_double_huge_neg_exp.json", true },
			{ "i_number_huge_exp.json", true },
			{ "i_number_neg_int_huge_exp.json", true },
			{ "i_number_pos_double_huge_exp.json", true },
			{ "i_number_real_neg_overflow.json", true },
			{ "i_number_real_pos_overflow.json", true },
			{ "i_number_real_underflow.json", true },
			{ "i_number_too_big_neg_int.json", true },
			{ "i_number_too_big_pos_int.json", true },
			{ "i_number_very_big_negative_int.json", true },
		};

		/// <summary>
		/// Files the validator gets wrong today, with the sub-stage that fixes them. Keyed by "utf8/name" or
		/// "utf16/name".
		/// </summary>
		private static readonly Dictionary<string, string> KnownGaps = new()
		{
		};

		public static IEnumerable<TestCaseData> Cases()
		{
			var folder = FindCorpus();

			if (folder == null)
			{
				yield return new TestCaseData(null, null).SetName("Corpus not found")
					.Ignore($"{CorpusFolder} not found above the project folder.");
				yield break;
			}

			var strictUtf8 = new UTF8Encoding(false, true);

			foreach (var path in Directory.GetFiles(folder, "*.json"))
			{
				var name = Path.GetFileName(path);

				yield return new TestCaseData("utf8", path).SetName($"utf8/{name}");

				// UTF-16 only where the file is valid UTF-8: invalid bytes have no UTF-16 form
				try
				{
					strictUtf8.GetString(File.ReadAllBytes(path));
				}
				catch (DecoderFallbackException)
				{
					continue;
				}

				yield return new TestCaseData("utf16", path).SetName($"utf16/{name}");
			}
		}

		[TestCaseSource(nameof(Cases))]
		public void Structural(string encoding, string path)
		{
			var name = Path.GetFileName(path);
			var key = $"{encoding}/{name}";
			var bytes = File.ReadAllBytes(path);

			var result = encoding == "utf8" ? ValidateUtf8(bytes) : ValidateUtf16(Encoding.UTF8.GetString(bytes));
			var accepted = result.ErrorCode == JsonOperationError.None;
			var verdict = accepted ? "accepted" : $"rejected with {result.ErrorCode} at {result.CharacterIndex}";

			bool expected;

			if (name.StartsWith("y_", StringComparison.Ordinal))
				expected = true;
			else if (name.StartsWith("n_", StringComparison.Ordinal))
				expected = false;
			else if (ImplementationDefined.TryGetValue(name, out expected) == false)
			{
				Assert.Pass($"Undecided; currently {verdict}.");
				return;
			}

			if (KnownGaps.TryGetValue(key, out var gap))
			{
				Assert.AreNotEqual(expected, accepted, $"Fixed: remove {key} from KnownGaps (it was: {gap}).");
				Assert.Pass($"Known gap ({gap}); currently {verdict}.");
				return;
			}

			Assert.AreEqual(expected, accepted, $"Expected {(expected ? "accepted" : "rejected")}, got {verdict}.");
		}

		/// <summary>A git-ignored folder of the repository, found by walking up from the project; or null.</summary>
		internal static string FindCorpus(string folder = CorpusFolder)
		{
			for (var directory = new DirectoryInfo(Directory.GetCurrentDirectory()); directory != null;
			     directory = directory.Parent)
			{
				var candidate = Path.Combine(directory.FullName, folder);

				if (Directory.Exists(candidate))
					return candidate;
			}

			return null;
		}

		internal static JsonOperationResult ValidateUtf8(byte[] bytes)
		{
			var padded = new byte[bytes.Length + Padding];
			Array.Copy(bytes, padded, bytes.Length);

			var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);

			try
			{
				JsonValidator.ValidateUtf8(new ReadOnlySpan<byte>(padded, 0, bytes.Length), JsonValidationOptions.None,
					ref context, out var result);

				return result;
			}
			finally
			{
				context.Dispose();
			}
		}

		internal static JsonOperationResult ValidateUtf16(string text)
		{
			var padded = new char[text.Length + Padding];
			text.CopyTo(0, padded, 0, text.Length);

			var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);

			try
			{
				JsonValidator.ValidateUtf16(new ReadOnlySpan<char>(padded, 0, text.Length), JsonValidationOptions.None,
					ref context, out var result);

				return result;
			}
			finally
			{
				context.Dispose();
			}
		}
	}
}
