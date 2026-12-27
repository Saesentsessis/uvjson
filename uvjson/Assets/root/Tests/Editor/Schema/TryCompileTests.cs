using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>Schemas from text at runtime: both encodings, their errors, and the names in them.</summary>
	public class TryCompileTests
	{
		// Characters of one to four bytes, in keys, names and between them
		private const string MixedText = "{ \"имя\": #anchor(Имя 🎮) #string, \"é\": [ #ref(Имя 🎮) ], #optional \"日本🎮\": #anchor(日) { \"a\": #number(min: 1, max: 5) }, \"b\": #ref(日) }";

		#region Text

		[TestCase("#bool", "true", "1")]
		[TestCase("  [ #number ]\n", "[1]", "[true]")]
		[TestCase("{ \"ключ\": #number }", "{\"ключ\":1}", "{\"ключ \":1}")]
		[TestCase("{ \"🎮\": #string(max: 2) }", "{\"🎮\":\"🎮\"}", "{\"🎮\":\"🎮a\"}")]
		[TestCase(MixedText, "{\"имя\":\"a\",\"é\":[\"b\"],\"b\":{\"a\":5}}", "{\"имя\":\"a\",\"é\":[\"b\"],\"b\":{\"a\":6}}")]
		public void BothEncodings_GiveTheSameSchema(string text, string valid, string invalid)
		{
			Assert.IsTrue(NativeJsonSchema.TryCompile(Encoding.UTF8.GetBytes(text), Allocator.Persistent, out var utf8, out var result), result.ToString(text));
			Assert.IsTrue(NativeJsonSchema.TryCompile(text, Allocator.Persistent, out var utf16, out result), result.ToString(text));

			using (utf8)
			using (utf16)
			{
				CollectionAssert.AreEqual(utf8.Nodes.ToArray(), utf16.Nodes.ToArray());
				CollectionAssert.AreEqual(utf8.Properties.ToArray(), utf16.Properties.ToArray());
				CollectionAssert.AreEqual(utf8.Keys.ToArray(), utf16.Keys.ToArray());

				Assert.AreEqual(JsonOperationError.None, result.ErrorCode);
				Assert.AreEqual(JsonOperationError.None, Validate(utf16, valid).ErrorCode);
				Assert.AreNotEqual(JsonOperationError.None, Validate(utf16, invalid).ErrorCode);
			}
		}

		// Every length of plain text before other characters, since four units are converted at once
		[Test]
		public void EveryCharacter_IsConverted()
		{
			for (var code = 0x20; code <= 0x10FFFF; code += code < 0x900 ? 1 : 211)
			{
				if (code is '"' or '\\' or >= 0xD800 and < 0xE000)
					continue;

				var key = new string('a', code % 9) + char.ConvertFromUtf32(code) + "bcdefgh"[..(code % 7)];

				Assert.IsTrue(NativeJsonSchema.TryCompile($"{{ \"{key}\": #any }}", Allocator.Persistent, out var schema, out _), key);
				Assert.AreEqual(key, Encoding.UTF8.GetString(schema.Keys.ToArray()));
				schema.Dispose();
			}
		}

		[Test]
		public void ByteOrderMark_IsSkipped()
		{
			var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("[ #number ]")).ToArray();

			Assert.IsTrue(NativeJsonSchema.TryCompile(bytes, Allocator.Persistent, out var utf8, out _));
			Assert.IsTrue(NativeJsonSchema.TryCompile("\uFEFF[ #number ]", Allocator.Persistent, out var utf16, out _));
			utf8.Dispose();
			utf16.Dispose();

			bytes[^1] = (byte)'?';
			Assert.IsFalse(NativeJsonSchema.TryCompile(bytes, Allocator.Persistent, out _, out var result));
			Assert.AreEqual(bytes.Length - 1, result.CharacterIndex);
			Assert.IsFalse(NativeJsonSchema.TryCompile("\uFEFF[ #number ?", Allocator.Persistent, out _, out result));
			Assert.AreEqual("\uFEFF[ #number ".Length, result.CharacterIndex);
		}

		[TestCase(Allocator.Temp)]
		[TestCase(Allocator.TempJob)]
		[TestCase(Allocator.Persistent)]
		public void Schema_CanUseEveryAllocator(Allocator allocator)
		{
			Assert.IsTrue(NativeJsonSchema.TryCompile("[ #bool ]", allocator, out var schema, out _));
			Assert.AreEqual(JsonOperationError.None, Validate(schema, "[true]").ErrorCode);
			schema.Dispose();
			Assert.IsFalse(schema.IsCreated);
		}

		// Where a game may parse its downloads
		[Test]
		public void OtherThreads_CanCompile()
		{
			var failures = new List<string>();

			var threads = Enumerable.Range(0, 4).Select(index => new Thread(() =>
			{
				try
				{
					for (var i = 0; i < 200; i++)
					{
						var isCompiled = NativeJsonSchema.TryCompile($"{{ \"key{index}\": #anchor(A) #nullable [ #number(min: {i}) ], \"b\": #nullable #ref(A) }}", Allocator.Persistent, out var schema, out var result);

						if (isCompiled == false)
							throw new Exception(result.ToString());

						schema.Dispose();
					}
				}
				catch (Exception exception)
				{
					lock (failures)
						failures.Add(exception.ToString());
				}
			})).ToArray();

			foreach (var thread in threads)
				thread.Start();

			foreach (var thread in threads)
				thread.Join();

			CollectionAssert.IsEmpty(failures);
		}

		#endregion

		#region Errors

		[TestCase("", JsonOperationError.UnexpectedEndWhileParsingValue, 0, "")]
		[TestCase("[ #boo ]", JsonOperationError.InvalidDeclaration, 3, "#boo")]
		[TestCase("{ \"ключ🎮\": #boo }", JsonOperationError.InvalidDeclaration, 13, "#boo")]
		[TestCase("{ \"ключ🎮\": #ref(Имя 🎮) }", JsonOperationError.FoundUnresolvedReference, 17, "Имя 🎮")]
		[TestCase("[ #anchor(é) #anchor(é) #bool ]", JsonOperationError.DuplicateAnchorDeclaration, 21, "é")]
		[TestCase("{ \"é\": #bool, \"é\": #bool }", JsonOperationError.DuplicatePropertyDeclaration, 14, "\"é\"")]
		[TestCase("{ \"é\": #bool é }", JsonOperationError.InvalidObjectContinuation, 13, "é")]
		[TestCase("{ \"é\": 日 }", JsonOperationError.InvalidDeclaration, 7, "日")]
		public void Errors_CountInTheUnitsOfTheText(string text, JsonOperationError code, int index, string token)
		{
			Assert.IsFalse(NativeJsonSchema.TryCompile(text, Allocator.Persistent, out var schema, out var result));

			Assert.IsFalse(schema.IsCreated);
			Assert.AreEqual(code, result.ErrorCode);
			Assert.AreEqual(index, result.CharacterIndex);
			Assert.AreEqual(token, result.GetToken(text).ToString());
		}

		// The message has the character, not the first byte of it
		[Test]
		public void Messages_ShowTheCharacter()
		{
			const string text = "{ \"é\": #bool 日 }";
			NativeJsonSchema.TryCompile(text, Allocator.Persistent, out _, out var result);

			StringAssert.Contains("'日'", result.ToString(text));
			StringAssert.Contains("'日'", result.ToString());
			Assert.AreEqual('日', (uint)result.ErrorMetadata);
		}

		[Test]
		public void Errors_AreTheSameInBothEncodings()
		{
			var random = new Random(3);
			var codes = new HashSet<JsonOperationError>();
			var inserted = new[] { "é", "日", "🎮", "\"", "{", "}", "]", ",", ":", "#", "(", ")", " ", "\\", "\n", "\u0001" };

			for (var i = 0; i < 6000; i++)
			{
				var characters = new List<string>();

				for (var at = 0; at < MixedText.Length; at += char.IsSurrogatePair(MixedText, at) ? 2 : 1)
					characters.Add(MixedText.Substring(at, char.IsSurrogatePair(MixedText, at) ? 2 : 1));

				for (var changes = random.Next(1, 4); changes > 0; changes--)
				{
					var at = random.Next(characters.Count);

					switch (random.Next(3))
					{
						case 0: characters[at] = inserted[random.Next(inserted.Length)]; break;
						case 1: characters.Insert(at, inserted[random.Next(inserted.Length)]); break;
						default: characters.RemoveRange(at, Math.Min(random.Next(1, 9), characters.Count - at)); break;
					}

					if (characters.Count == 0)
						characters.Add(" ");
				}

				var text = string.Concat(characters);
				var bytes = Encoding.UTF8.GetBytes(text);
				var isCompiled = NativeJsonSchema.TryCompile(bytes, Allocator.Persistent, out var utf8, out var expected);

				Assert.AreEqual(isCompiled, NativeJsonSchema.TryCompile(text, Allocator.Persistent, out var utf16, out var result), text);
				utf8.Dispose();
				utf16.Dispose();
				codes.Add(result.ErrorCode);

				Assert.AreEqual(expected.ErrorCode, result.ErrorCode, text);

				if (isCompiled)
					continue;

				Assert.AreEqual(Encoding.UTF8.GetCharCount(bytes, 0, expected.CharacterIndex), result.CharacterIndex, text);
				Assert.AreEqual(Encoding.UTF8.GetCharCount(bytes, 0, expected.TokenStart), result.TokenStart, text);
				Assert.AreEqual(Encoding.UTF8.GetString(expected.GetToken(bytes)), result.GetToken(text).ToString(), text);
				Assert.AreEqual(Reason(expected.ToString(bytes)), Reason(result.ToString(text)), text);
			}

			Assert.Greater(codes.Count, 12);
		}

		// Without the position and the token: columns count bytes or chars, and so does the part of a long token that is shown
		private static string Reason(string message) => Regex.Replace(message, @" \(\d+:\d+\)(: .*)?$", "", RegexOptions.Singleline);

		// Longer than the result can hold, in bytes and in chars
		[TestCase(40000)]
		[TestCase(70000)]
		public void LongTokens_AreComplete(int length)
		{
			var key = "\"" + new string('é', length) + "\"";
			var text = $"{{ {key}: #bool, {key}: #bool }}";

			Assert.IsFalse(NativeJsonSchema.TryCompile(text, Allocator.Persistent, out _, out var result));
			Assert.AreEqual(JsonOperationError.DuplicatePropertyDeclaration, result.ErrorCode);
			Assert.AreEqual(Math.Min(length + 2, ushort.MaxValue), result.TokenLength);
			Assert.AreEqual(key, result.GetToken(text).ToString());
		}

		// '<' is the first half of a pair and '>' the second one: test names can't have them
		[TestCase("{ \"a<\": #bool }", 4)]
		[TestCase("{ \"a>\": #bool }", 4)]
		[TestCase("{ \"><\": #bool }", 3)]
		[TestCase("{ \"<<>\": #bool }", 3)]
		[TestCase("{ \"<>>\": #bool }", 5)]
		[TestCase("#bool <", 6)]
		public void LoneSurrogates_AreAnError(string pattern, int index)
		{
			var text = pattern.Replace('<', '\uD83C').Replace('>', '\uDFAE');

			Assert.IsFalse(NativeJsonSchema.TryCompile(text, Allocator.Persistent, out var schema, out var result));

			Assert.IsFalse(schema.IsCreated);
			Assert.AreEqual(JsonOperationError.LoneSurrogate, result.ErrorCode);
			Assert.AreEqual(index, result.CharacterIndex);
			Assert.AreEqual(1, result.TokenLength);
			Assert.AreEqual(text[index], (uint)result.ErrorMetadata);
			StringAssert.Contains(((int)text[index]).ToString("X4"), result.ToString(text));
		}

		#endregion

		#region Memory

		[Test]
		public void NoMemoryIsLeft()
		{
			void CompileAll()
			{
				foreach (var text in new[] { MixedText, "{ \"a\": #ref(B) }", "[", "\uD800", "", "{ \"a\": #nullable #unique [ #number ], \"a\": #any }" })
				{
					if (NativeJsonSchema.TryCompile(text, Allocator.Persistent, out var utf16, out _))
						utf16.Dispose();

					if (NativeJsonSchema.TryCompile(Encoding.UTF8.GetBytes(text), Allocator.Persistent, out var utf8, out _))
						utf8.Dispose();
				}
			}

			CompileAll();
			UnsafeUtility.ForgiveLeaks();
			CompileAll();

			Assert.AreEqual(0, UnsafeUtility.CheckForLeaks());
		}

		[Test]
		public unsafe void Text_IsReadUpToItsEndOnly()
		{
			GuardedMemory.RequireSupport();
			using var memory = new GuardedMemory(4096);

			for (var length = MixedText.Length; length > 0; length--)
			{
				var text = MixedText[..length];
				var bytes = Encoding.UTF8.GetBytes(text);
				var utf8 = new ReadOnlySpan<byte>(memory.PlaceAtEnd(bytes), bytes.Length);
				var isCompiled = NativeJsonSchema.TryCompile(utf8, Allocator.Persistent, out var schema, out _);
				schema.Dispose();

				var utf16 = new ReadOnlySpan<char>(memory.PlaceAtEnd(text), length);
				Assert.AreEqual(isCompiled, NativeJsonSchema.TryCompile(utf16, Allocator.Persistent, out schema, out _));
				schema.Dispose();
			}
		}

		#endregion

		#region Names

		// Both names have the same 32-bit hash
		[Test]
		public void NamesWithTheSameHash_AreDifferent()
		{
			using var schema = TestUtils.CompileSchema(
				"{ \"a\": #anchor(email) #number, \"b\": #anchor(qutebzyb) #bool, \"c\": #ref(email), \"d\": #ref(qutebzyb) }");

			Assert.AreEqual(JsonOperationError.None, Validate(schema, "{\"a\":1,\"b\":true,\"c\":2,\"d\":false}").ErrorCode);
			Assert.AreNotEqual(JsonOperationError.None, Validate(schema, "{\"a\":1,\"b\":true,\"c\":false,\"d\":2}").ErrorCode);

			Assert.IsFalse(NativeJsonSchema.TryCompile("{ \"a\": #anchor(email) #number, \"c\": #ref(qutebzyb) }", Allocator.Persistent, out _, out var result));
			Assert.AreEqual(JsonOperationError.FoundUnresolvedReference, result.ErrorCode);
		}

		// Took over a minute when every reference walked the whole chain
		[Test]
		public void LongChains_AreWalkedOnce()
		{
			const int count = 100_000;
			var links = Enumerable.Range(0, count).Select(i => $"\"k{i}\": #anchor(N{i}) " + (i == count - 1 ? "#bool" : $"#ref(N{i + 1})"));
			var watch = System.Diagnostics.Stopwatch.StartNew();

			using var schema = TestUtils.CompileSchema("{ " + string.Join(", ", links) + " }");

			Assert.Less(watch.Elapsed.TotalSeconds, 10);
			Assert.AreEqual(2, schema.Nodes.Length);
			Assert.AreEqual(count, schema.Properties.Length);
		}

		// Chains through a nullable copy. Nullable are x and what leads to "#anchor(A) #nullable", not what comes after it
		[TestCase("{ \"a\": #anchor(A) #nullable #ref(B), \"b\": #anchor(B) #ref(C), \"c\": #anchor(C) #number, \"x\": #nullable #ref(D), \"d\": #anchor(D) #ref(A) }", "ad")]
		[TestCase("{ \"x\": #nullable #ref(D), \"d\": #anchor(D) #ref(A), \"a\": #anchor(A) #nullable #ref(B), \"b\": #anchor(B) #ref(C), \"c\": #anchor(C) #number }", "ad")]
		[TestCase("{ \"x\": #nullable #ref(D), \"d\": #anchor(D) #ref(A), \"e\": #ref(D), \"a\": #anchor(A) [ #nullable #ref(B) ], \"b\": #anchor(B) #ref(C), \"c\": #anchor(C) #number }", "")]
		public void Nullable_AppliesToItsOwnPlace(string text, string nullable)
		{
			using var schema = TestUtils.CompileSchema(text);

			foreach (var property in schema.Properties)
			{
				var key = Encoding.UTF8.GetString(schema.Keys.AsReadOnlySpan().Slice(property.KeyOffset, property.KeyLength));

				Assert.AreEqual(key == "x" || nullable.Contains(key), schema.Nodes[property.NodeIndex].IsNullable, key);
			}
		}

		[Test]
		public void NullableCopies_OfUniqueArrays_StayUnique()
		{
			const int count = 500;
			var arrays = Enumerable.Range(0, count).Select(i => $"\"a{i}\": #anchor(A{i}) #unique(id) [ {{ \"id\": #ref(Id), \"v\": #number(max: {i}) }} ], \"b{i}\": #nullable #ref(A{i})");
			using var schema = TestUtils.CompileSchema($"#flexible {{ \"id\": #anchor(Id) #number, {string.Join(", ", arrays).Replace("\"a", "#optional \"a").Replace("\"b", "#optional \"b")} }}");

			foreach (var i in new[] { 0, 1, count / 2, count - 1 })
			{
				Assert.AreEqual(JsonOperationError.None, Validate(schema, $"{{\"id\":1,\"b{i}\":null}}").ErrorCode);
				Assert.AreEqual(JsonOperationError.None, Validate(schema, $"{{\"id\":1,\"b{i}\":[{{\"id\":1,\"v\":0}},{{\"id\":2,\"v\":0}}]}}").ErrorCode);
				Assert.AreEqual(JsonOperationError.DuplicateArrayElement, Validate(schema, $"{{\"id\":1,\"b{i}\":[{{\"id\":1,\"v\":0}},{{\"id\":1,\"v\":0}}]}}").ErrorCode);
				Assert.AreEqual(JsonOperationError.DuplicateArrayElement, Validate(schema, $"{{\"id\":1,\"a{i}\":[{{\"id\":1,\"v\":0}},{{\"id\":1,\"v\":0}}]}}").ErrorCode);
			}
		}

		#endregion

		private static JsonOperationResult Validate(in NativeJsonSchema schema, string json)
		{
			var context = JsonValidationContext.ForSchema(schema.AsView(), JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);
			JsonValidator.ValidateSchemaUtf16(json, schema.AsView(), JsonValidationOptions.None, ref context, out var result);
			context.Dispose();

			return result;
		}
	}
}
