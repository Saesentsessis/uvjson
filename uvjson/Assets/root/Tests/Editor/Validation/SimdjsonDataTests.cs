using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Results;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// Structural validation of simdjson's test data, in UTF-8 and, where the file is valid UTF-8, in UTF-16: its
	/// <c>pass</c> and <c>fail</c> files, its adversarial files (all malformed) and its real-world documents (all valid).
	/// </summary>
	/// <remarks>
	/// Third-party and without a stated licence, so not part of the repository or the package: it lives in the
	/// git-ignored <c>External/simdjson-data</c> folder (source and commit in its <c>SOURCE.txt</c>). Without it the tests
	/// are ignored. The differential tests run the same files.
	/// </remarks>
	public class SimdjsonDataTests
	{
		internal const string CheckerFolder = "External/simdjson-data/jsonchecker";
		internal const string ExamplesFolder = "External/simdjson-data/jsonexamples";
		private const string AdversarialFolder = CheckerFolder + "/adversarial";

		/// <summary>Files named "fail" that are valid here.</summary>
		private static readonly HashSet<string> AcceptedFailures = new()
		{
			// Any value may be the root
			"fail01_EXCLUDE.json",
			// 20 levels deep: within JsonValidationContext.DefaultMaxDepth
			"fail18_EXCLUDE.json",
			// Duplicate keys: RFC 8259 allows them, and structural validation doesn't track keys
			"fail39_EXCLUDE.json",
			// Numbers outside the 64-bit range: range is the schema's job
			"fail41_toolarge.json",
			"fail60.json",
			"fail73.json"
		};

		public static IEnumerable<TestCaseData> CheckerCases() => Cases(CheckerFolder, SearchOption.TopDirectoryOnly);

		public static IEnumerable<TestCaseData> ExampleCases() => Cases(ExamplesFolder, SearchOption.AllDirectories);

		[TestCaseSource(nameof(CheckerCases))]
		public void CheckerFile_HasItsVerdict(string path)
		{
			var name = Path.GetFileName(path);

			AssertVerdict(path, name.StartsWith("pass", StringComparison.Ordinal) || AcceptedFailures.Contains(name));
		}

		[TestCaseSource(nameof(ExampleCases))]
		public void RealDocument_IsAccepted(string path) => AssertVerdict(path, true);

		[Test]
		public void AdversarialFiles_AreRejected()
		{
			var folder = ConformanceTests.FindCorpus(AdversarialFolder);

			if (folder == null)
				Assert.Ignore($"{AdversarialFolder} not found above the project folder.");

			var files = Directory.GetFiles(folder, "*.json", SearchOption.AllDirectories);
			Assert.IsNotEmpty(files);

			foreach (var path in files)
				AssertVerdict(path, false);
		}

		/// <summary>The text of a file, or null if it isn't valid UTF-8 (it has no UTF-16 form then).</summary>
		internal static string DecodeOrNull(byte[] bytes)
		{
			try
			{
				return new UTF8Encoding(false, true).GetString(bytes);
			}
			catch (ArgumentException)
			{
				return null;
			}
		}

		private static IEnumerable<TestCaseData> Cases(string corpus, SearchOption search)
		{
			var folder = ConformanceTests.FindCorpus(corpus);

			if (folder == null)
				return new[]
				{
					new TestCaseData((string)null).SetName($"{corpus} not found")
						.Ignore($"{corpus} not found above the project folder.")
				};

			return Directory.GetFiles(folder, "*.json", search)
				.Select(path => new TestCaseData(path).SetName(path.Substring(folder.Length + 1).Replace('\\', '/')));
		}

		private static void AssertVerdict(string path, bool isValid)
		{
			var bytes = File.ReadAllBytes(path);
			var text = DecodeOrNull(bytes);

			AssertVerdict(ConformanceTests.ValidateUtf8(bytes), isValid, $"UTF-8 {path}");

			if (text != null)
				AssertVerdict(ConformanceTests.ValidateUtf16(text), isValid, $"UTF-16 {path}");
		}

		private static void AssertVerdict(in JsonOperationResult result, bool isValid, string context)
		{
			if (result.ErrorCode == JsonOperationError.None != isValid)
				Assert.Fail($"{context}: {result.ErrorCode} at {result.CharacterIndex}, expected " +
				            (isValid ? "a valid document." : "an error."));
		}
	}
}
