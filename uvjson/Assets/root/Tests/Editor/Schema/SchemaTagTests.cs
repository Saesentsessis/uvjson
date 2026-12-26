using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Compiler;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>Finding #ref and #anchor in schema text a block at a time, and keys that several objects share.</summary>
	public class SchemaTagTests
	{
		private static readonly string[] Pieces =
		{
			"#ref(A)", "#anchor(B)", "#ref()", "#", " ", "\"#ref(x)\"", "\"\\\"#ref(x)\"", "abc", "\n", "{", ":", "                                        ",
			// Only in text that doesn't compile
			"#ref(", "#anchor(", ")", "\"", "\\", "\\\"", "#anchor(a\"b)", "#ref(a\\b)"
		};

		// Against a search character by character, with tags and strings at every place of a block and across two
		[Test]
		public void Tags_AreFoundOutsideStringsOnly()
		{
			var random = new System.Random(20261228);
			var count = 0;

			for (var run = 0; run < 20000; run++)
			{
				var kinds = random.Next(3) == 0 ? Pieces.Length : 12;
				var text = string.Concat(Enumerable.Range(0, random.Next(30)).Select(_ => Pieces[random.Next(kinds)]));

				var references = new List<string>();
				var anchors = new List<string>();
				FindTags(text, references, anchors);

				var referenceRanges = new UnsafeList<RangeInt>(4, Allocator.Persistent);
				var anchorRanges = new UnsafeList<RangeInt>(4, Allocator.Persistent);
				JsonUtils.ExtractTags(Encoding.UTF8.GetBytes(text), ref referenceRanges, ref anchorRanges);

				CollectionAssert.AreEqual(references, NamesOf(text, in referenceRanges), text);
				CollectionAssert.AreEqual(anchors, NamesOf(text, in anchorRanges), text);
				count += references.Count + anchors.Count;

				referenceRanges.Dispose();
				anchorRanges.Dispose();
			}

			Assert.Greater(count, 20000);
		}

		private static void FindTags(string text, List<string> references, List<string> anchors)
		{
			for (var i = 0; i < text.Length; i++)
			{
				if (text[i] == '"')
				{
					for (i++; i < text.Length && text[i] != '"'; i++)
						i += text[i] == '\\' ? 1 : 0;

					continue;
				}

				var isReference = string.CompareOrdinal(text, i, "#ref(", 0, 5) == 0;
				var start = i + (isReference ? 5 : 8);

				if (isReference == false && string.CompareOrdinal(text, i, "#anchor(", 0, 8) != 0)
					continue;

				i = text.IndexOf(')', start);

				if (i < 0)
					return;

				(isReference ? references : anchors).Add(text.Substring(start, i - start));
			}
		}

		private static IEnumerable<string> NamesOf(string text, in UnsafeList<RangeInt> ranges)
		{
			var names = new List<string>();

			foreach (var range in ranges)
				names.Add(text.Substring(range.start, range.length));

			return names;
		}

		[Test]
		public unsafe void Classifier_FindsEveryCharacter()
		{
			var random = new System.Random(20261229);
			var block = stackalloc byte[64];

			for (var run = 0; run < 2000; run++)
			{
				ulong hash = 0, quote = 0, backslash = 0;

				for (var i = 0; i < 64; i++)
				{
					// The other values are one bit away, or have the top bit
					block[i] = run < 4 ? (byte)(run * 64 + i) : Encoding.ASCII.GetBytes("#\"\\")[random.Next(3)];

					if (run >= 4 && random.Next(2) == 0)
						block[i] ^= (byte)(1 << random.Next(8));

					hash |= block[i] == '#' ? 1ul << i : 0ul;
					quote |= block[i] == '"' ? 1ul << i : 0ul;
					backslash |= block[i] == '\\' ? 1ul << i : 0ul;
				}

				SchemaTagClassifier.Classify(block, out var hashes, out var quotes, out var backslashes);
				Assert.AreEqual((hash, quote, backslash), (hashes, quotes, backslashes));

				SchemaTagClassifier.ClassifyScalar(block, out hashes, out quotes, out backslashes);
				Assert.AreEqual((hash, quote, backslash), (hashes, quotes, backslashes));
			}
		}

		// A key belongs to one object at a time, and goes back to the outer one when the inner one ends
		[TestCase("{ \"a\": { \"a\": { \"a\": #bool }, \"b\": #bool }, \"b\": #bool }", JsonOperationError.None)]
		[TestCase("{ \"a\": { \"a\": #bool }, \"a\": #bool }", JsonOperationError.DuplicatePropertyDeclaration)]
		[TestCase("{ \"x\": { \"a\": #bool, \"b\": { \"a\": #bool }, #optional \"a\": #bool } }", JsonOperationError.DuplicatePropertyDeclaration)]
		[TestCase("{ \"a\": #bool, \"b\": [ { \"a\": #any, \"b\": #any } ], \"c\": #bool }", JsonOperationError.None)]
		[TestCase("{ \"a\": #bool, \"\\u0061\": #bool }", JsonOperationError.DuplicatePropertyDeclaration)]
		public void Keys_CanRepeatInOtherObjectsOnly(string text, JsonOperationError expected)
		{
			Assert.AreEqual(expected, SchemaCompilerTests.CompileError(text, out _));
		}

		// Other files are compiled with the same tables, to report their errors too
		[Test]
		public void FileAfterABrokenOne_CanUseItsKeys()
		{
			var context = new NativeJsonSchema.ImportContext(1, 1, Allocator.Persistent);

			try
			{
				foreach (var text in new[] { "{ \"a\": { \"b\": { \"c\": #boo } } }", "{ \"c\": #bool, \"b\": #bool, \"a\": #bool }" })
				{
					using var data = new NativeArray<byte>(Encoding.UTF8.GetBytes(text), Allocator.Persistent);
					context.OperationResult.Value = default;
					NativeJsonSchema.Traverse(data, ref context);
				}

				Assert.AreEqual(JsonOperationError.None, context.OperationResult.Value.ErrorCode);
				Assert.AreEqual(3, context.Properties.Length);
				Assert.AreEqual("abc", Encoding.UTF8.GetString(context.Keys.AsArray().ToArray()));
			}
			finally
			{
				context.Dispose();
			}
		}

		// Equal objects share a node whatever the order of their keys, but not if a key is optional in one only
		[TestCase("{ \"x\": { \"a\": #bool, \"b\": #any }, \"y\": { \"b\": #any, \"a\": #bool } }", 4)]
		[TestCase("{ \"x\": { \"a\": #bool, \"b\": #any }, \"y\": { \"a\": #any, \"b\": #bool } }", 5)]
		[TestCase("{ \"x\": { \"a\": #bool, #optional \"b\": #any }, \"y\": { #optional \"a\": #bool, \"b\": #any } }", 5)]
		[TestCase("{ \"x\": { \"a\": #bool }, \"y\": #flexible { \"a\": #bool } }", 4)]
		[TestCase("{ \"x\": { \"a\": #bool }, \"y\": { #optional \"a\": #bool }, \"z\": { \"a\": #bool } }", 4)]
		public void EqualObjects_ShareANode(string text, int nodeCount)
		{
			using var schema = TestUtils.CompileSchema(text);
			Assert.AreEqual(nodeCount, schema.Nodes.Length);
		}
	}
}
