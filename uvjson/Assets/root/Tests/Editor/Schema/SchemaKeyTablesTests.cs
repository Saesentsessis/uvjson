using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Compiler;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Saesentsessis.Json.Schema.Validation.Core.Validators;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// <see cref="SchemaKeyTables"/> through <see cref="JsonSchemaLeaves{TUnits}.FindByTable"/>: every declared key is found,
	/// and any other key is reported as undeclared only if it is plain ASCII without escapes (the rest is decoded first).
	/// </summary>
	public unsafe class SchemaKeyTablesTests
	{
		private static readonly Regex Plain = new Regex("^[\\x20-\\x21\\x23-\\x5B\\x5D-\\x7F]+\\z", RegexOptions.CultureInvariant);

		[Test]
		public void EveryKey_IsFound_AndNoOther([Values(1, 2, 3, 4, 5, 8, 9, 16, 17, 31, 32, 33, 48, 63, 64)] int count)
		{
			var random = new Random(count);

			for (var round = 0; round < 8; round++)
			{
				var keys = new HashSet<string>();

				while (keys.Count < count)
					keys.Add(RandomKey(random));

				using var schema = Compile(keys);
				var view = schema.AsView();
				var root = view.Nodes[view.RootIndex];
				var properties = view.Properties + root.PropertiesStartIndex;
				var table = view.KeyTables + root.PropertiesStartIndex * SchemaKeyTables.BytesPerProperty;

				Assert.AreNotEqual(0u, SchemaKeyTables.Seed(table, count), "no table");

				var declared = keys.ToArray();

				for (var i = 0; i < count; i++)
				{
					var expected = declared[i].Length <= SchemaKeyTables.MaxKeyLength ? i : JsonSchemaLeaves<Utf8CodeUnits>.UnknownKey;
					AssertFind(expected, declared[i], view, properties, count, table);
				}

				for (var i = 0; i < 200; i++)
				{
					var other = i % 2 == 0 ? RandomKey(random) : Mutate(declared[random.Next(count)], random);

					if (keys.Contains(other))
						continue;

					var expected = other.Length <= SchemaKeyTables.MaxKeyLength && Plain.IsMatch(other)
						? JsonSchemaLeaves<Utf8CodeUnits>.UndeclaredKey
						: JsonSchemaLeaves<Utf8CodeUnits>.UnknownKey;
					AssertFind(expected, other, view, properties, count, table);
				}
			}
		}

		[Test]
		public void EveryCharacter_IsPlainOrNot()
		{
			using var schema = Compile(new[] { "key" });
			var view = schema.AsView();
			var properties = view.Properties + view.Nodes[view.RootIndex].PropertiesStartIndex;

			// Not the quote, which ends a key
			for (var c = 1; c < 0x250; c++)
			for (var at = 0; at < 12 && c != 0x22; at++)
			{
				var key = new string('a', at) + (char)c + new string('b', 11 - at);
				var expected = Plain.IsMatch(key) ? JsonSchemaLeaves<Utf8CodeUnits>.UndeclaredKey : JsonSchemaLeaves<Utf8CodeUnits>.UnknownKey;

				AssertFind(expected, key, view, properties, 1, view.KeyTables);
			}
		}

		// Where there are no vectors, which no whole validation in the Editor reaches
		[Test]
		public void UnitsBeforeQuote_WithoutVectors_AgreesWithThem()
		{
			var random = new Random(16);
			var units = new char[16];

			for (var round = 0; round < 20000; round++)
			{
				for (var i = 0; i < units.Length; i++)
					units[i] = "\"!#a\u00a2\u0122\u2222\u8022"[random.Next(8) == 0 ? 0 : 1 + random.Next(7)];

				var expected = Array.IndexOf(units, '"');
				expected = expected < 0 ? 16 : expected;

				fixed (char* utf16 = units)
				{
					var data = (byte*)utf16;
					var codeUnits = default(Utf16CodeUnits);

					Assert.AreEqual(expected, codeUnits.UnitsBeforeQuote(data, 0));
					Assert.AreEqual(expected, NarrowText.UnitsBeforeQuote(codeUnits.LoadNarrow(data, 0), codeUnits.LoadNarrow(data, 8)));
				}

				var bytes = Array.ConvertAll(units, unit => (byte)unit);
				expected = Array.IndexOf(bytes, (byte)'"');
				expected = expected < 0 ? 16 : expected;

				fixed (byte* utf8 = bytes)
				{
					var codeUnits = default(Utf8CodeUnits);

					Assert.AreEqual(expected, codeUnits.UnitsBeforeQuote(utf8, 0));
					Assert.AreEqual(expected, NarrowText.UnitsBeforeQuote(codeUnits.LoadNarrow(utf8, 0), codeUnits.LoadNarrow(utf8, 8)));
				}
			}
		}

		[Test]
		public void WiderObjects_HaveNoTable()
		{
			const int count = SchemaKeyTables.MaxProperties + 1;

			using var schema = Compile(Enumerable.Range(0, count).Select(i => $"key{i}"));
			var view = schema.AsView();

			AssertFind(JsonSchemaLeaves<Utf8CodeUnits>.UnknownKey, "key0", view, view.Properties, count, view.KeyTables);
		}

		// The key is followed by its quote and enough other units, as inside a document
		private static void AssertFind(int expected, string key, in JsonSchemaView view, RuntimeJsonSchemaProperty* properties,
			int count, byte* table)
		{
			var text = key + "\":1,\"another\":2,";
			var bytes = Encoding.UTF8.GetBytes(text);

			fixed (byte* utf8 = bytes)
				Assert.AreEqual(expected, JsonSchemaLeaves<Utf8CodeUnits>.FindByTable(properties, count, view.Keys, table, utf8,
					bytes.Length, 0), $"UTF-8 '{key}'");

			fixed (char* utf16 = text)
				Assert.AreEqual(expected, JsonSchemaLeaves<Utf16CodeUnits>.FindByTable(properties, count, view.Keys, table,
					(byte*)utf16, text.Length, 0), $"UTF-16 '{key}'");
		}

		private static NativeJsonSchema Compile(IEnumerable<string> keys) =>
			TestUtils.CompileSchema("{ " + string.Join(", ", keys.Select(key => $"\"{key}\": #number")) + " }");

		// Few letters, so that keys share starts and ends; up to three units longer than a table takes
		private static string RandomKey(Random random)
		{
			const string letters = "abAB_01";
			var builder = new StringBuilder();
			builder.Append(letters[random.Next(5)]);

			for (var length = random.Next(3, SchemaKeyTables.MaxKeyLength + 4); builder.Length < length;)
				builder.Append(letters[random.Next(letters.Length)]);

			return builder.ToString();
		}

		private static string Mutate(string key, Random random)
		{
			var at = random.Next(key.Length);

			switch (random.Next(4))
			{
				case 0: return key + "a";
				case 1: return key.Length > 1 ? key.Substring(0, key.Length - 1) : "b";
				case 2: return key.Remove(at, 1).Insert(at, "-");
				default: return key.Remove(at, 1).Insert(at, ((char)random.Next(0x80, 0x500)).ToString());
			}
		}
	}
}
