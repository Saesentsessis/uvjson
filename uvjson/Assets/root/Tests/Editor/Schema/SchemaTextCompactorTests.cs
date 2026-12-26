using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Compiler;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>Names stored inside other names, in the key block and in symbols.</summary>
	public class SchemaTextCompactorTests
	{
		[TestCase("UseStyle", "UseStyle,Style")]
		[TestCase("UseStyle", "Style,UseStyle")]
		[TestCase("UseStyle", "Use,UseStyle,Style,seSt,e")]
		// Inside a name that is itself inside another one
		[TestCase("abcdef", "c,bcd,abcdef,cd")]
		[TestCase("UseStylestyle", "UseStyle,style")]
		// The end of one is the start of another
		[TestCase("UseStyleName", "UseStyle,StyleName,Style")]
		[TestCase("UseStyleName", "StyleName,UseStyle")]
		[TestCase("abcdefgh", "efgh,cdef,abcd")]
		// The longest overlap comes first, whatever the order
		[TestCase("xabcyzabq", "xabc,abq,abcyz")]
		// Names that lead to each other in a circle are cut once
		[TestCase("cabc", "abc,cab")]
		[TestCase("abcda", "abc,bcd,cda")]
		// A name can't overlap itself
		[TestCase("abab", "abab")]
		// The first 8 bytes are the same, or all there is
		[TestCase("12345678x12345678yz", "12345678x,12345678,12345678yz,345678y")]
		[TestCase("012345678x012345678y", "012345678x,012345678y")]
		[TestCase("aaaaaaaaaaaaaaaa", "a,aa,aaaaaaaa,aaaaaaaaa,aaaaaaaaaaaaaaaa")]
		[TestCase("same", "same,same,same")]
		[TestCase("ab", "a,,ab,")]
		[TestCase("", "")]
		public void Names_AreStoredInOthers(string expected, string names)
		{
			Assert.AreEqual(expected, Encoding.UTF8.GetString(Compact(names.Split(',').Select(Encoding.UTF8.GetBytes).ToArray())));
		}

		[Test]
		public void LongNames_ShareText()
		{
			var name = new string('a', 100000);

			Assert.AreEqual(name + "bcd", Encoding.UTF8.GetString(Compact(
				new[] { "ab", name, name + "b", name.Substring(1) + "bc", "abcd" }.Select(Encoding.UTF8.GetBytes).ToArray())));
		}

		// Joining the longest overlaps first saves at least half of what is possible
		[Test]
		public void RandomNames_AreJoined()
		{
			var random = new System.Random(20261226);
			var isBest = 0;

			for (var run = 0; run < 3000; run++)
			{
				// Zeros are the filling of short starts, and high bytes would be negative as signed ones
				var alphabet = new byte[][] { new byte[] { 0, 1 }, new byte[] { 0x7F, 0x80, 0xFF }, Encoding.UTF8.GetBytes("abcdefgh") }[random.Next(3)];
				var names = Enumerable.Range(0, random.Next(1, 7))
					.Select(_ => Enumerable.Range(0, random.Next(random.Next(1, 14))).Select(_ => alphabet[random.Next(alphabet.Length)]).ToArray())
					.ToArray();

				// Bytes as characters
				var texts = names.Select(name => string.Concat(name.Select(value => (char)value))).Distinct().ToArray();
				var stored = texts.Where(name => texts.All(other => other == name || other.Contains(name, StringComparison.Ordinal) == false)).ToArray();
				var best = MostShared(stored, 0, -1);
				var shared = stored.Sum(name => name.Length) - Compact(names).Length;

				Assert.LessOrEqual(shared, best, $"Run {run}");
				Assert.GreaterOrEqual(shared * 2, best, $"Run {run}");
				isBest += shared == best ? 1 : 0;
			}

			Assert.Greater(isBest, 2700);
		}

		// Over all orders of the names that aren't in "used" yet
		private static int MostShared(IReadOnlyList<string> names, int used, int last)
		{
			var best = 0;

			for (var i = 0; i < names.Count; i++)
			{
				if ((used & 1 << i) == 0)
					best = Math.Max(best, (last < 0 ? 0 : Overlap(names[last], names[i])) + MostShared(names, used | 1 << i, i));
			}

			return best;
		}

		private static int Overlap(string first, string second)
		{
			var length = Math.Min(first.Length, second.Length);

			while (string.CompareOrdinal(first, first.Length - length, second, 0, length) != 0)
				length--;

			return length;
		}

		// Many names: each has its text, and none of a lone name's bytes is stored twice
		[Test]
		public void ManyNames_KeepTheirText()
		{
			var random = new System.Random(20261227);

			for (var run = 0; run < 300; run++)
			{
				var letters = random.Next(1, 26);
				var names = Enumerable.Range(0, random.Next(1, 400))
					.Select(_ => Enumerable.Range(0, random.Next(random.Next(1, 40))).Select(_ => (byte)('a' + random.Next(letters))).ToArray())
					.ToArray();
				var texts = names.Select(Encoding.UTF8.GetString).Distinct().ToArray();
				var stored = texts.Where(name => texts.All(other => other == name || other.Contains(name, StringComparison.Ordinal) == false));

				Assert.LessOrEqual(Compact(names).Length, stored.Sum(name => name.Length), $"Run {run}");
			}
		}

		[Test]
		public void SchemaWithSharedKeys_ValidatesTheSame([Values(0, 200)] int spaces)
		{
			const string text = "{ \"Style\": #number, \"UseStyle\": #bool, #optional \"Use\": #string, " +
			                    "#optional \"inner\": { \"in\": #number, \"e\": #bool } }";
			using var schema = TestUtils.CompileSchema(text);

			Assert.AreEqual("UseStyle" + "inner", Encoding.UTF8.GetString(schema.Keys.ToArray()));

			AssertVerdict(in schema, "{\"Style\":1,\"UseStyle\":true}", JsonOperationError.None);
			AssertVerdict(in schema, "{\"UseStyle\":true,\"Use\":\"x\",\"inner\":{\"e\":true,\"in\":1},\"Style\":1}", JsonOperationError.None);
			AssertVerdict(in schema, "{\"Style\":true,\"UseStyle\":true}", JsonOperationError.ValueIsNotANumber);
			AssertVerdict(in schema, "{\"UseStyle\":true,\"Use\":\"x\"}", JsonOperationError.MissingRequiredFields);
			AssertVerdict(in schema, "{\"Style\":1,\"UseStyle\":true,\"UseStyl\":1}", JsonOperationError.UndeclaredObjectKey);
			AssertVerdict(in schema, "{\"Style\":1,\"UseStyle\":true,\"seStyle\":1}", JsonOperationError.UndeclaredObjectKey);
			AssertVerdict(in schema, "{\"Style\":1,\"UseStyle\":true,\"Style\":1}", JsonOperationError.DuplicateObjectKey);

			void AssertVerdict(in NativeJsonSchema target, string json, JsonOperationError expected)
			{
				json = new string(' ', spaces) + json;
				using var context = JsonValidationContext.ForSchema(target.AsView(), 8, Allocator.Persistent);
				var mutableContext = context;

				JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(json), target.AsView(), JsonValidationOptions.None,
					ref mutableContext, out var utf8);
				JsonValidator.ValidateSchemaUtf16(json, target.AsView(), JsonValidationOptions.None, ref mutableContext, out var utf16);

				Assert.AreEqual(expected, utf8.ErrorCode, json);
				Assert.AreEqual(expected, utf16.ErrorCode, json);

				if (expected == JsonOperationError.MissingRequiredFields)
					Assert.AreEqual("Style", Encoding.UTF8.GetString(utf8.GetMissingKey(target.AsView()).ToArray()));
			}
		}

		// Objects that differ only in a key that starts like the other's aren't the same object
		[Test]
		public void KeysWithTheSameStart_DontMergeObjects()
		{
			using var schema = TestUtils.CompileSchema("{ \"a\": { \"Use\": #bool }, \"b\": { \"UseStyle\": #bool } }");

			Assert.AreEqual(4, schema.Nodes.Length);
		}

		[Test]
		public void EmptyKey_NeedsNoText()
		{
			using var schema = TestUtils.CompileSchema("{ \"\": #number }");
			Assert.AreEqual(0, schema.Keys.Length);

			using var context = JsonValidationContext.ForSchema(schema.AsView(), 8, Allocator.Persistent);
			var mutableContext = context;
			JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes("{\"\":1}"), schema.AsView(), JsonValidationOptions.None,
				ref mutableContext, out var result);

			Assert.AreEqual(JsonOperationError.None, result.ErrorCode);
		}

		// Every range has to have the text it had
		private static unsafe byte[] Compact(IReadOnlyList<byte[]> names)
		{
			var text = names.SelectMany(name => name).Append((byte)'!').ToArray();
			var ranges = new UnsafeList<RangeInt>(4, Allocator.TempJob);
			var result = new UnsafeList<byte>(4, Allocator.TempJob);
			var start = 0;

			foreach (var name in names)
			{
				ranges.Add(new RangeInt(start, name.Length));
				start += name.Length;
			}

			try
			{
				fixed (byte* textPtr = text)
					SchemaTextCompactor.Compact(textPtr, ref ranges, ref result);

				var compacted = new ReadOnlySpan<byte>(result.Ptr, result.Length).ToArray();

				for (var i = 0; i < names.Count; i++)
				{
					Assert.AreEqual(names[i].Length, ranges[i].length);
					CollectionAssert.AreEqual(names[i], compacted.AsSpan(ranges[i].start, ranges[i].length).ToArray());
				}

				return compacted;
			}
			finally
			{
				ranges.Dispose();
				result.Dispose();
			}
		}
	}
}
