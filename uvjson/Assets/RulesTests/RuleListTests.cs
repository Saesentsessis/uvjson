using System;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Rules;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Saesentsessis.Tests.Json.Schema.Rules
{
	public class RuleListTests
	{
		private TextSchema _schema;

		private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

		[TearDown]
		public void DestroySchema()
		{
			if (_schema != null)
				Object.DestroyImmediate(_schema);
		}

		// Both lists have to agree. Returns the message, or null for a document that passes
		private static string Check<TRule>(string document, params TRule[] rules) where TRule : class, IUtf8Rule, IUtf16Rule
		{
			var utf8Rules = new Utf8RuleList(rules);
			var utf16Rules = new Utf16RuleList(rules);
			var context = utf8Rules.CreateContext(Allocator.Persistent);

			try
			{
				var bytes = Utf8(document);
				var passes = utf8Rules.Validate(bytes, ref context, out var failure);

				Assert.AreEqual(passes, utf16Rules.Validate(document, ref context, out var utf16Failure));
				Assert.AreEqual(failure.RuleIndex, utf16Failure.RuleIndex);
				Assert.AreEqual(failure.Result.ErrorCode, utf16Failure.Result.ErrorCode);

				if (passes)
					return null;

				Assert.AreEqual(failure.ToString(bytes).Replace("bytes", "chars"), utf16Failure.ToString(document));
				return failure.ToString(bytes);
			}
			finally
			{
				context.Dispose();
			}
		}

		private MatchesSchema Schema(string text, JsonValidationOptions options = JsonValidationOptions.None)
		{
			_schema = TextSchema.Create(text);
			return new MatchesSchema(_schema, options);
		}

		[TestCase("{\"a\": [1, 2]}", null)]
		[TestCase("{\"a\": 1, \"a\": 2}", null)]
		[TestCase("[1 2]", "(1:4)")]
		[TestCase("", "empty")]
		public void IsValidJson_ChecksTheDocument(string document, string message) => AssertMessage(message, Check(document, new IsValidJson()));

		[Test]
		public void IsValidJson_CanRejectDuplicateKeys() =>
			AssertMessage("Duplicate object key", Check("{\"a\": 1, \"a\": 2}", new IsValidJson(true)));

		[TestCase("{\"id\": 1}", null)]
		[TestCase("{\"id\": 11}", "less than or equal to 10. (1:8): 11")]
		[TestCase("{}", "Missing required key 'id'. (1:2)")]
		public void MatchesSchema_ChecksTheDocument(string document, string message) =>
			AssertMessage(message, Check(document, Schema("{ \"id\": #number(max: 10) }")));

		[Test]
		public void MatchesSchema_WithoutSchema_LetsNothingPass() =>
			AssertMessage("Schema view is empty", Check("{}", new MatchesSchema()));

		[Test]
		public void MatchesSchema_UsesItsOptions()
		{
			Assert.IsNull(Check("", Schema("#bool", JsonValidationOptions.AllowEmpty)));
		}

		[Test]
		public void CreateContext_IsLargeEnoughForWideObjects()
		{
			var keys = Enumerable.Range(0, 130).ToArray();
			var rule = Schema("{" + string.Join(",", keys.Select(i => $"\"k{i}\": #number")) + "}");

			Assert.IsNull(Check("{" + string.Join(",", keys.Select(i => $"\"k{i}\": {i}")) + "}", rule));
		}

		[TestCase("12345", null)]
		[TestCase("123456", "The document has 6 bytes, and 5 are allowed.")]
		public void MaxLength_CountsUnits(string document, string message) => AssertMessage(message, Check(document, new MaxLength(5)));

		[TestCase(" \t\r\n1", null)]
		[TestCase(" \t\r\n", "The document is empty.")]
		[TestCase("", "The document is empty.")]
		public void IsNotEmpty_IgnoresWhitespace(string document, string message) => AssertMessage(message, Check(document, new IsNotEmpty()));

		[TestCase("[1]", -1)]
		[TestCase("[1, 2, 3]", 0)]
		[TestCase("[1", 2)]
		[TestCase("  ", 1)]
		public void Validate_StopsAtTheFirstFailure(string document, int ruleIndex)
		{
			var rules = new Utf8RuleList(new IUtf8Rule[] { new MaxLength(6), new IsNotEmpty(), new IsValidJson() });
			var context = rules.CreateContext(Allocator.Persistent);
			var passes = rules.Validate(Utf8(document), ref context, out var failure);
			context.Dispose();

			Assert.AreEqual(ruleIndex < 0, passes);

			if (passes == false)
				Assert.AreEqual(ruleIndex, failure.RuleIndex);
		}

		[Test]
		public void EmptyList_LetsEverythingPass() => Assert.IsNull(Check<IsNotEmpty>("?"));

		[Test]
		public void RuleThatIsNotPicked_LetsNothingPass()
		{
			AssertMessage("No rule is picked", Check("1", new IsNotEmpty(), null));
		}

		[Test]
		public void ContextTooDeep_IsReported()
		{
			var rules = new Utf8RuleList(new IUtf8Rule[] { new IsValidJson() }, 2);
			var context = rules.CreateContext(Allocator.Persistent);
			var passes = rules.Validate(Utf8("[[1]]"), ref context, out var failure);
			context.Dispose();

			Assert.IsFalse(passes);
			Assert.AreEqual(JsonOperationError.ScopeDepthLimitExceeded, failure.Result.ErrorCode);
		}

		[Test]
		public void HasNoByteOrderMark_FindsIt()
		{
			var rules = new Utf8RuleList(new IUtf8Rule[] { new HasNoByteOrderMark(), new IsValidJson() });
			var context = rules.CreateContext(Allocator.Persistent);
			var bytes = Utf8("[1]");
			var marked = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(bytes).ToArray();

			var passes = rules.Validate(bytes, ref context, out _);
			var markedPasses = rules.Validate(marked, ref context, out var failure);
			context.Dispose();

			Assert.IsTrue(passes);
			Assert.IsFalse(markedPasses);
			AssertMessage("byte-order mark", failure.ToString(marked));
			// Why the rule exists
			Assert.Throws<ArgumentException>(() => JsonUtility.FromJson<Vector2>(Encoding.UTF8.GetString(marked).Replace("[1]", "{}")));
		}

		[Test]
		public void ShowToken_False_LeavesTheTokenOut()
		{
			var rules = new Utf8RuleList(new IUtf8Rule[] { Schema("#string") });
			var context = rules.CreateContext(Allocator.Persistent);
			rules.Validate(Utf8("1234"), ref context, out var failure);
			context.Dispose();

			StringAssert.Contains("1234", failure.ToString(Utf8("1234")));
			StringAssert.DoesNotContain("1234", failure.ToString(Utf8("1234"), false));
		}

		[Test]
		public void Validate_DoesNotAllocate()
		{
			var rules = new Utf8RuleList(new IUtf8Rule[] { new MaxLength(100), new IsNotEmpty(), new HasNoByteOrderMark(), Schema("[ #number ]") });
			var context = rules.CreateContext(Allocator.Persistent);
			var bytes = Utf8("[1, 2, 3]");
			rules.Validate(bytes, ref context, out _);

			var recorder = Recorder.Get("GC.Alloc");
			recorder.FilterToCurrentThread();
			recorder.enabled = false;
			// Starts at zero
			_ = recorder.sampleBlockCount;
			recorder.enabled = true;

			var passes = true;

			for (var i = 0; i < 100; i++)
				passes &= rules.Validate(bytes, ref context, out _);

			recorder.enabled = false;
			var allocations = recorder.sampleBlockCount;
			recorder.CollectFromAllThreads();
			context.Dispose();

			Assert.IsTrue(passes);
			Assert.AreEqual(0, allocations);
		}

		[Test]
		public void DocumentCheck_LogsWhyADocumentFails()
		{
			var gameObject = new GameObject();

			try
			{
				var check = gameObject.AddComponent<DocumentCheck>();
				UnityEditor.EditorJsonUtility.FromJsonOverwrite("{}", check);
				RuleListInspectorTests.AddRule(check, "rules", typeof(IsValidJson));

				Assert.IsTrue(check.Check(Utf8("[1]")));
				LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"^Rule 1 failed: .*\(1:4\)$"));
				Assert.IsFalse(check.Check(Utf8("[1 2]")));
			}
			finally
			{
				Object.DestroyImmediate(gameObject);
			}
		}

		private static void AssertMessage(string part, string message)
		{
			if (part == null)
				Assert.IsNull(message);
			else
				StringAssert.Contains(part, message);
		}
	}
}
