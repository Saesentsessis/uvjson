using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Scratch project only: generates the NEON device check's cases with their x64 results, and builds the APKs.
/// Batch mode: -executeMethod NeonCheckBuild.Generate, then NeonCheckBuild.BuildArm64 / BuildArmv7.
/// </summary>
public static class NeonCheckBuild
{
	private const string Pieces = "abcxyz019-+.eE ";

	// Different keys once decoded, as they are written in JSON. Before Schemas, which uses it
	private static readonly string[] AnyKeys =
	{
		"level-1", "1001", "", "my key", "a\\\\b", "a\\bb", "\u00e9", "\u00c3\u00a9", "\u65e5\u672c", "\ud83d\ude00", "q\\\"q",
		"id", "a-key-over-15-units"
	};

	private static readonly string[] Schemas =
	{
		"#flexible {}",
		"[ #string ]",
		"[ { \"id\": #number(min: 0), \"name\": #string, \"tags\": [ #string ], \"ok\": #bool, #optional \"x\": #decimal } ]",
		"[ [ #number ] ]",
		"#flexible { \"text\": #string, #optional \"n\": #number }",
		"[ #string(min: 3, max: 32) ]",
		"[ #string(min: 20, max: 90) ]",
		"[ #number ]",
		"[ #decimal ]",
		"[ #decimal(min: -1000, max: 99.5) ]",
		"[ { \"id\": #number, #optional \"title\": #number, \"price\": #number, #optional \"startTime\": #number, " +
		"\"category\": #number, #optional \"aLongerKeyThanTheTable\": #number } ]",
		"[ #flexible { \"id\": #number, \"weight\": #number } ]",
		"[ #flexible { " + string.Join(", ", AnyKeys.Select(key => $"#optional \"{key}\": #number")) + " } ]",
		"[ #flexible {} ]",
		"#unique [ #string ]",
		"#unique [ #number ]",
		"#unique [ #decimal ]",
		"#unique [ #number(min: 0, max: 63) ]",
		"#unique(id) [ #flexible { \"id\": #string, #optional \"n\": #number } ]",
		"[ { \"a\": #nullable #number(min: 0, max: 9), \"b\": #nullable #string(min: 1, max: 20), \"c\": #any, #optional \"d\": #nullable [ #nullable #bool ], " +
		"#optional \"e\": #nullable #ref(E), \"f\": #anchor(E) { \"g\": #nullable #decimal } } ]",
		"[ #any ]",
		"#unique [ #nullable #number ]",
		"#unique(id) [ #nullable { \"id\": #nullable #string, #optional \"n\": #any } ]",
		"[ #number(min: 3, max: 18446744073709551000) ]",
		"#unique [ #number(min: 0, max: 18446744073709551615) ]"
	};

	public static void Generate()
	{
		var random = new System.Random(20261130);
		var schemas = Schemas.ToList();
		schemas.Add(File.ReadAllText("Assets/Data/Monkey.uvjsonschema"));

		var compiled = schemas.Select(NeonCheck.Compile).ToList();
		var cases = new List<NeonCheck.Case>();
		var documents = new List<string>();

		// Random documents of 1 to about 6000 units, mutated half the time
		for (var i = 0; i < 1500; i++)
			documents.Add(Mutate(RandomDocument(random, random.Next(4) == 0 ? 400 : random.Next(1, 60)), random));

		// Tricky pieces at every offset across two blocks, inside a long enough document (two-stage) and a short one
		string[] tricky =
		{
			"\\\"", "\\\\", "\\n", "\\u00e9", "\\uD83D\\uDE00", "\\uD83D", "\\u12G4", "\\q", "é", "日本", "😀", "\t",
			"\u0001", "a\"b", "\\\\\\\"", "   ", "1.5e+3", "true", "null"
		};

		foreach (var piece in tricky)
		for (var pad = 0; pad < 140; pad++)
		{
			documents.Add("[\"" + new string('a', pad) + piece + "\", " + new string('1', 1) + ", \"" + new string('b', 140) + "\"]");
			documents.Add("{\"" + new string('k', pad % 40) + "\": \"" + piece + "\"}");
		}

		// The sample
		var monkey = File.ReadAllText("Assets/Data/Monkey.json");
		documents.Add(monkey);

		for (var length = 0; length < monkey.Length; length += Math.Max(1, monkey.Length / 300))
			documents.Add(monkey.Substring(0, length));

		foreach (var json in documents)
		{
			var utf8 = Encoding.UTF8.GetBytes(json);
			var utf16 = Encoding.Unicode.GetBytes(json);
			var schema = random.Next(schemas.Count);

			Add(cases, NeonCheck.Kind.StructuralUtf8, 0, utf8, compiled);
			Add(cases, NeonCheck.Kind.StructuralUtf16, 0, utf16, compiled);
			Add(cases, NeonCheck.Kind.SchemaUtf8, schema, utf8, compiled);
			Add(cases, NeonCheck.Kind.SchemaUtf16, schema, utf16, compiled);

			// And a UTF-8 byte broken in place
			if (utf8.Length > 0)
			{
				byte[] broken = { 0x80, 0xBF, 0xC0, 0xC3, 0xE2, 0xED, 0xF0, 0xF4, 0xFF, 0x00, 0x1F, 0x5C, 0x22 };
				var copy = (byte[])utf8.Clone();
				copy[random.Next(copy.Length)] = broken[random.Next(broken.Length)];
				Add(cases, NeonCheck.Kind.StructuralUtf8, 0, copy, compiled);
			}
		}

		AddLimits(cases, compiled, random);
		AddNumbers(cases, compiled, random);
		AddUnsigned(cases, compiled, random);
		AddBrokenText(cases, compiled, random);
		AddDecimals(cases, compiled, random);
		AddKeys(cases, compiled, random);
		AddAnyKeys(cases, compiled, random);
		AddRepeatedObjects(cases, compiled, random);
		AddUniqueArrays(cases, compiled, random);
		AddNulls(cases, compiled, random);

		foreach (var schema in compiled)
			schema.Dispose();

		Directory.CreateDirectory("Assets/Resources");
		File.WriteAllBytes("Assets/Resources/neon_cases.bytes", NeonCheck.Write(schemas, cases, SchemaCases(random)));

		var failing = cases.Count(c => c.Code != JsonOperationError.None);
		var twoStage = cases.Count(c => c.Data.Length / (c.Kind == NeonCheck.Kind.StructuralUtf16 || c.Kind == NeonCheck.Kind.SchemaUtf16 ? 2 : 1) >= 128);
		Debug.Log($"NEONCHECK generated {cases.Count} cases ({failing} failing, {twoStage} of 128 units or more)");
	}

	// Strings of 0 to 150 characters against both limited schemas, counted in each of the three ways
	private static void AddLimits(List<NeonCheck.Case> cases,
		List<Saesentsessis.Json.Schema.NativeJsonSchema> compiled, System.Random random)
	{
		JsonValidationOptions[] options =
		{
			JsonValidationOptions.None, JsonValidationOptions.StringLengthInCodePoints,
			JsonValidationOptions.StringLengthInInputUnits
		};
		string[] pieces =
		{
			"a", "b", "u", "text", "é", "Ж", "日", "😀", "\\\\", "\\\"", "\\n", "\\u00e9", "\\u0075", "\\uD83D\\uDE00", "\\\\u"
		};

		for (var i = 0; i < 4000; i++)
		{
			var builder = new StringBuilder("[");
			builder.Append(' ', random.Next(0, 40)).Append('"').Append('x', random.Next(3) == 0 ? 25 : 3).Append("\", \"");

			for (var count = random.Next(0, random.Next(2) == 0 ? 12 : 70); count > 0; count--)
				builder.Append(pieces[random.Next(3) == 0 ? random.Next(3) : random.Next(pieces.Length)]);

			builder.Append('"').Append(' ', random.Next(0, 3)).Append(']').Append(' ', random.Next(4) == 0 ? 128 : 0);

			var json = builder.ToString();
			var schema = 5 + random.Next(2);

			foreach (var option in options)
			{
				Add(cases, NeonCheck.Kind.SchemaUtf8, schema, Encoding.UTF8.GetBytes(json), compiled, option);
				Add(cases, NeonCheck.Kind.SchemaUtf16, schema, Encoding.Unicode.GetBytes(json), compiled, option);
			}
		}
	}

	// Valid and broken numbers around the 32-unit window
	private static void AddNumbers(List<NeonCheck.Case> cases,
		List<Saesentsessis.Json.Schema.NativeJsonSchema> compiled, System.Random random)
	{
		const string units = "0123456789012345678901234567890123456789-+.eE/:\u0130";

		for (var i = 0; i < 4000; i++)
		{
			var builder = new StringBuilder("[");

			for (var count = random.Next(1, 40); count > 0; count--)
			{
				for (var length = random.Next(1, random.Next(8) == 0 ? 45 : 12); length > 0; length--)
					builder.Append((char)('0' + random.Next(length == 1 ? 10 : 9) + (builder[builder.Length - 1] == ',' ? 1 : 0)));

				if (random.Next(4) == 0)
					builder.Append('.').Append(random.Next(100000));

				if (random.Next(6) == 0)
					builder.Append(random.Next(2) == 0 ? "e+" : "E-").Append(random.Next(300));

				builder.Append(count > 1 ? "," : "]");
			}

			if (random.Next(2) == 0)
				builder[random.Next(builder.Length)] = units[random.Next(units.Length)];

			var json = builder.ToString();
			var schema = 7 + random.Next(2);

			Add(cases, NeonCheck.Kind.StructuralUtf8, 0, Encoding.UTF8.GetBytes(json), compiled);
			Add(cases, NeonCheck.Kind.StructuralUtf16, 0, Encoding.Unicode.GetBytes(json), compiled);
			Add(cases, NeonCheck.Kind.SchemaUtf8, schema, Encoding.UTF8.GetBytes(json), compiled);
			Add(cases, NeonCheck.Kind.SchemaUtf16, schema, Encoding.Unicode.GetBytes(json), compiled);
		}
	}

	// Mostly 17 to 20 digits, around the limits of the last two schemas
	private static void AddUnsigned(List<NeonCheck.Case> cases,
		List<Saesentsessis.Json.Schema.NativeJsonSchema> compiled, System.Random random)
	{
		string[] edges =
		{
			"18446744073709551615", "18446744073709551616", "18446744073709551000", "18446744073709551001", "9223372036854775807", "9223372036854775808",
			"20000000000000000000", "99999999999999999999", "184467440737095516150", "0", "-0", "3", "2", "-3", "01", "1.5", "1e3", "-", "00000000000000000003"
		};

		for (var i = 0; i < 3000; i++)
		{
			var builder = new StringBuilder("[");

			for (var count = random.Next(1, 30); count > 0; count--)
			{
				if (random.Next(40) == 0)
					builder.Append(edges[random.Next(edges.Length)]);
				else
					builder.Append(((ulong)random.Next(1 << 30) << 34 | (ulong)random.Next(1 << 30) << 4 | 3) >> random.Next(random.Next(3) == 0 ? 62 : 12));

				builder.Append(count > 1 ? "," : "]");
			}

			if (random.Next(4) == 0)
				builder[random.Next(builder.Length)] = "0123456789-+.e/:"[random.Next(16)];

			var json = builder.ToString();
			var schema = Schemas.Length - 1 - random.Next(2);

			Add(cases, NeonCheck.Kind.SchemaUtf8, schema, Encoding.UTF8.GetBytes(json), compiled);
			Add(cases, NeonCheck.Kind.SchemaUtf16, schema, Encoding.Unicode.GetBytes(json), compiled);
		}
	}

	// Decimals of every length around 8 units, with and without limits, and exponents around the range of a double
	private static void AddDecimals(List<NeonCheck.Case> cases,
		List<Saesentsessis.Json.Schema.NativeJsonSchema> compiled, System.Random random)
	{
		string[] edges =
		{
			"1e999", "-1e999", "1e308", "1e309", "1.7976931348623157e308", "1.7976931348623159e308", "1e-1000", "1e0001", "0e999",
			"1.", ".5", "00.5", "0.5", "-0.25", "1.5E", "1.5e+", "99.5", "99.50", "99.6", "-1000", "-1000.1", "123456.7", "1234567", "12345678",
			"1.234567", "-1.23456", "0.0000001"
		};

		for (var i = 0; i < 4000; i++)
		{
			var builder = new StringBuilder("[");

			for (var count = random.Next(1, 60); count > 0; count--)
			{
				if (random.Next(12) == 0)
					builder.Append(edges[random.Next(edges.Length)]);
				else
				{
					builder.Append(random.Next(4) == 0 ? "-" : "").Append(random.Next(random.Next(2) == 0 ? 10 : 100));

					if (random.Next(5) != 0)
					{
						builder.Append('.');

						for (var digits = random.Next(1, random.Next(3) == 0 ? 24 : 5); digits > 0; digits--)
							builder.Append((char)('0' + random.Next(10)));
					}
				}

				builder.Append(count > 1 ? random.Next(3) == 0 ? ", " : "," : "]");
			}

			var json = builder.ToString();
			var schema = 8 + random.Next(2);

			Add(cases, NeonCheck.Kind.SchemaUtf8, schema, Encoding.UTF8.GetBytes(json), compiled);
			Add(cases, NeonCheck.Kind.SchemaUtf16, schema, Encoding.Unicode.GetBytes(json), compiled);
		}
	}

	// Objects with their keys in any order, some missing, repeated, undeclared or misspelt
	private static void AddKeys(List<NeonCheck.Case> cases,
		List<Saesentsessis.Json.Schema.NativeJsonSchema> compiled, System.Random random)
	{
		string[] required = { "id", "price", "category" };
		string[] optional = { "title", "startTime", "aLongerKeyThanTheTable" };
		string[] others = { "weight", "idx", "i", "categor", "categoryy", "start-Time", "pricę", "7up", "_x", "", "undeclaredAndLongKey" };

		for (var i = 0; i < 6000; i++)
		{
			var builder = new StringBuilder("[");
			var schema = 10 + random.Next(2);

			for (var count = random.Next(1, 20); count > 0; count--)
			{
				var keys = required.Concat(optional.Where(_ => random.Next(2) == 0)).ToList();

				if (schema == 11)
				{
					keys.Add("weight");
					keys.AddRange(others.Where(key => key.Length > 6 && key.All(char.IsLetter) && key[key.Length - 1] < 128 && random.Next(3) == 0));
				}

				if (random.Next(20) == 0)
					keys.Add(random.Next(3) == 0 ? keys[0] : others[random.Next(others.Length)]);

				if (random.Next(40) == 0)
					keys.RemoveAt(random.Next(keys.Count));

				builder.Append('{')
					.Append(string.Join(",", keys.OrderBy(_ => random.Next()).Select(key => $"\"{key}\":{random.Next(1000)}")))
					.Append(count > 1 ? "}," : "}]");
			}

			var json = builder.ToString();

			Add(cases, NeonCheck.Kind.SchemaUtf8, schema, Encoding.UTF8.GetBytes(json), compiled);
			Add(cases, NeonCheck.Kind.SchemaUtf16, schema, Encoding.Unicode.GetBytes(json), compiled);
		}
	}

	// Declared and other keys, a third of them escaped where that's possible
	private static void AddAnyKeys(List<NeonCheck.Case> cases,
		List<Saesentsessis.Json.Schema.NativeJsonSchema> compiled, System.Random random)
	{
		const int schema = 12;

		for (var i = 0; i < 6000; i++)
		{
			var objects = new List<string>();

			for (var count = random.Next(1, 12); count > 0; count--)
			{
				var keys = AnyKeys.Where(_ => random.Next(2) == 0).OrderBy(_ => random.Next()).ToList();

				if (random.Next(8) == 0)
					keys.Add(new[] { "other-1", "~00e", "~q", "~ud83d", AnyKeys[random.Next(AnyKeys.Length)] }[random.Next(5)]
						.Replace('~', '\\'));

				objects.Add("{" + string.Join(",", keys.Select(key => $"\"{Escape(key, random)}\":{random.Next(1000)}")) + "}");
			}

			var json = "[" + string.Join(",", objects) + "]";

			Add(cases, NeonCheck.Kind.SchemaUtf8, schema, Encoding.UTF8.GetBytes(json), compiled);
			Add(cases, NeonCheck.Kind.SchemaUtf16, schema, Encoding.Unicode.GetBytes(json), compiled);
		}
	}

	// One unit as a \\u escape, unless the key has escapes already
	private static string Escape(string key, System.Random random, int oneIn = 3)
	{
		if (key.Length == 0 || key.IndexOf('\\') >= 0 || key.Any(char.IsSurrogate) || random.Next(oneIn) != 0)
			return key;

		var at = random.Next(key.Length);
		return key.Substring(0, at) + "\\u" + ((int)key[at]).ToString("x4") + key.Substring(at + 1);
	}

	// Long non-ASCII strings with up to two bytes (UTF-16: units) replaced: every way to break a sequence
	private static void AddBrokenText(List<NeonCheck.Case> cases,
		List<Saesentsessis.Json.Schema.NativeJsonSchema> compiled, System.Random random)
	{
		string[] pieces = { "a", "é", "߿", "ࠀ", "日", "퟿", "�", "😀", "\U0010FFFF", "\U00010000" };

		for (var i = 0; i < 6000; i++)
		{
			var builder = new StringBuilder("[\"");

			for (var count = random.Next(40, 120); count > 0; count--)
				builder.Append(pieces[random.Next(pieces.Length)]);

			var json = builder.Append("\", 1]").ToString();
			var utf8 = Encoding.UTF8.GetBytes(json);
			var utf16 = Encoding.Unicode.GetBytes(json);

			for (var count = random.Next(0, 3); count > 0; count--)
			{
				utf8[random.Next(utf8.Length)] = (byte)random.Next(256);
				var unit = random.Next(utf16.Length / 2) * 2;
				utf16[unit + 1] = (byte)(0xD8 + random.Next(8));
			}

			Add(cases, NeonCheck.Kind.StructuralUtf8, 0, utf8, compiled);
			Add(cases, NeonCheck.Kind.StructuralUtf16, 0, utf16, compiled);
		}
	}

	private static void Add(List<NeonCheck.Case> cases, NeonCheck.Kind kind, int schema, byte[] data,
		List<Saesentsessis.Json.Schema.NativeJsonSchema> compiled,
		JsonValidationOptions options = JsonValidationOptions.None)
	{
		var c = new NeonCheck.Case { Kind = kind, Schema = schema, Data = data, Options = options };
		var result = NeonCheck.Validate(c, compiled);

		c.Code = result.ErrorCode;
		c.Index = result.CharacterIndex;
		c.Metadata = result.ErrorMetadata;
		c.TokenLength = result.TokenLength;
		cases.Add(c);
	}

	// Undeclared keys of objects that are mostly alike, against a schema and with RejectDuplicateKeys
	private static void AddRepeatedObjects(List<NeonCheck.Case> cases,
		List<Saesentsessis.Json.Schema.NativeJsonSchema> compiled, System.Random random)
	{
		const int schema = 13;
		string[] names =
		{
			"id", "i", "idx", "", "name", "exactly8", "exactly15bytes_", "exactly16bytes__", "exactly17bytes___", "\u0416\u0438\u0437\u043d\u044c",
			"a key that is longer than two times sixteen bytes", "a key that is longer than two times sixteen bytez", "x", "y", "\\\"", "tab\\t"
		};

		for (var i = 0; i < 6000; i++)
		{
			var shapes = Enumerable.Range(0, random.Next(1, 4)).Select(_ => names.OrderBy(name => random.Next()).Take(random.Next(1, 12))
				.Concat(Enumerable.Range(0, random.Next(10) == 0 ? random.Next(150) : 0).Select(n => "key" + n)).ToList()).ToList();
			var different = random.Next(3) * 0.2;
			var colon = random.Next(4) == 0 ? " : " : ":";
			var builder = new StringBuilder("[");

			for (var count = random.Next(2, 40); count > 0; count--)
			{
				var keys = shapes[random.Next(shapes.Count)].ToList();

				if (random.NextDouble() < different)
					keys[random.Next(keys.Count)] = "new" + random.Next(50);

				if (random.Next(150) == 0)
					keys.Insert(random.Next(1, keys.Count + 1), keys[0]);

				var values = keys.Select(key => $"\"{Escape(key, random, 60)}\"{colon}" + (random.Next(30) == 0
					? "{" + string.Join(",", keys.Take(3).Select(inner => $"\"{inner}\":1")) + "}"
					: random.Next(1000).ToString()));

				builder.Append('{').Append(string.Join(",", values)).Append(count > 1 ? "}," : "}]");
			}

			var json = builder.ToString();

			// Now and then cut off or with a wrong unit
			if (random.Next(5) == 0)
				json = Mutate(json, random);

			var utf8 = Encoding.UTF8.GetBytes(json);
			var utf16 = Encoding.Unicode.GetBytes(json);

			Add(cases, NeonCheck.Kind.SchemaUtf8, schema, utf8, compiled);
			Add(cases, NeonCheck.Kind.SchemaUtf16, schema, utf16, compiled);
			Add(cases, NeonCheck.Kind.StructuralUtf8, 0, utf8, compiled, JsonValidationOptions.RejectDuplicateKeys);
			Add(cases, NeonCheck.Kind.StructuralUtf16, 0, utf16, compiled, JsonValidationOptions.RejectDuplicateKeys);
		}
	}

	// #unique arrays of every kind, half of them with an element twice, in another spelling if there is one
	private static void AddUniqueArrays(List<NeonCheck.Case> cases,
		List<Saesentsessis.Json.Schema.NativeJsonSchema> compiled, System.Random random)
	{
		const int firstSchema = 14;

		for (var i = 0; i < 8000; i++)
		{
			var kind = random.Next(5);
			var count = random.Next(1, kind == 3 ? 60 : random.Next(4) == 0 ? 300 : 30);
			var from = random.Next(-50, 1000);
			var elements = Enumerable.Range(0, count).Select(n => Element(kind, kind == 3 ? n : from + n, false, random))
				.OrderBy(_ => random.Next()).ToList();

			if (random.Next(2) == 0)
				elements.Insert(random.Next(count + 1), Element(kind, kind == 3 ? random.Next(count) : from + random.Next(count), true, random));

			var json = "[" + string.Join(random.Next(3) == 0 ? " , " : ",", elements) + "]";

			Add(cases, NeonCheck.Kind.SchemaUtf8, firstSchema + kind, Encoding.UTF8.GetBytes(json), compiled);
			Add(cases, NeonCheck.Kind.SchemaUtf16, firstSchema + kind, Encoding.Unicode.GetBytes(json), compiled);
		}
	}

	// null and values of any type, where a schema allows them and where it doesn't
	private static void AddNulls(List<NeonCheck.Case> cases,
		List<Saesentsessis.Json.Schema.NativeJsonSchema> compiled, System.Random random)
	{
		const int firstSchema = 19;
		string[] others = { "null", "1", "true", "\"\"", "[]", "{}", "nul", "nulls", "-", "\"\\q\"" };
		string[] anything = { "null", "[null,1]", "{\"x\":null,\"y\":[{}]}", "\"text\"", "-1.5e3", "false", "{\"x\":1,\"x\":2}", "[1,]", "[[[[]]]]", "01" };

		// Mostly what the schema wants, now and then something else
		string Pick(string value) => random.Next(40) == 0 ? others[random.Next(others.Length)] : random.Next(3) == 0 ? "null" : value;
		string Any() => anything[random.Next(random.Next(4) == 0 ? anything.Length : 6)];
		string Inner() => Pick("{\"g\":" + Pick(random.Next(1000) + ".25") + "}");

		for (var i = 0; i < 6000; i++)
		{
			var kind = random.Next(4);
			var elements = new List<string>();

			for (var count = random.Next(random.Next(4) == 0 ? 40 : 6); count > 0; count--)
			{
				switch (kind)
				{
					case 0:
						elements.Add($"{{\"a\":{Pick(random.Next(10).ToString())},\"b\":{Pick("\"some text\"")},\"c\":{Any()}" +
						             (random.Next(2) == 0 ? $",\"d\":{Pick($"[{Pick("true")},{Pick("false")}]")}" : "") +
						             (random.Next(2) == 0 ? $",\"e\":{Inner()}" : "") + $",\"f\":{(random.Next(20) == 0 ? "null" : "{\"g\":" + Pick("0.5") + "}")}}}");
						break;
					case 1:
						elements.Add(Any());
						break;
					case 2:
						elements.Add(random.Next(25) == 0 ? "null" : random.Next(3000).ToString());
						break;
					default:
						elements.Add(random.Next(5) == 0 ? "null" : $"{{\"id\":{(random.Next(25) == 0 ? "null" : $"\"i{random.Next(3000)}\"")},\"n\":{Any()}}}");
						break;
				}
			}

			var json = "[" + string.Join(random.Next(3) == 0 ? " ,\n\t" : ",", elements) + "]";

			if (random.Next(8) == 0)
				json = Mutate(json, random);

			Add(cases, NeonCheck.Kind.SchemaUtf8, firstSchema + kind, Encoding.UTF8.GetBytes(json), compiled);
			Add(cases, NeonCheck.Kind.SchemaUtf16, firstSchema + kind, Encoding.Unicode.GetBytes(json), compiled);
		}

		var added = cases.Skip(cases.Count - 12000).ToList();
		Debug.Log($"NEONCHECK of the 12000 cases with nulls {added.Count(c => c.Code == JsonOperationError.None)} are valid, " +
		          $"{added.Select(c => c.Code).Distinct().Count()} different verdicts");
	}

	private static string Element(int kind, int n, bool isRespelled, System.Random random)
	{
		var text = (n % 3 == 0 ? "item" : n % 3 == 1 ? "a rather long name for an item, number " : "\u0416") + n;
		text = "\"" + (isRespelled ? Escape(text, random, 2) : text) + "\"";

		switch (kind)
		{
			case 0:
				return text;
			case 1:
			case 3:
				return n.ToString();
			case 2:
				return n + (isRespelled ? ".50" : ".5");
			default:
				return random.Next(2) == 0 ? $"{{\"id\":{text},\"n\":{n}}}" : $"{{\"extra\":[1],\"id\":{text}}}";
		}
	}

	/// <summary>Checks the generated cases in the Editor. With --burst-disable-compilation, that is the code without vectors.</summary>
	public static void CheckInEditor()
	{
		NeonCheck.Run();
		BakedCheck.Run();
	}

	/// <summary>The same comparison on the desktop (AVX2). Pass --burst-force-sync-compilation.</summary>
	public static void BenchInEditor() => NeonBench.Run();

	public static void BuildArm64() => Build(AndroidArchitecture.ARM64, "neoncheck-arm64.apk");

	public static void BuildArmv7() => Build(AndroidArchitecture.ARMv7, "neoncheck-armv7.apk");

	private static void Build(AndroidArchitecture architecture, string apk)
	{
		var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
		new GameObject("NeonCheck").AddComponent<NeonCheck>();
		EditorSceneManager.SaveScene(scene, "Assets/NeonCheck.unity");

		PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, "com.saesentsessis.uvjsonneoncheck");
		PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
		// The strictest one: the baked schemas have to survive it
		PlayerSettings.SetManagedStrippingLevel(BuildTargetGroup.Android, ManagedStrippingLevel.High);
		PlayerSettings.Android.targetArchitectures = architecture;
		PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel22;

		var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
		{
			scenes = new[] { "Assets/NeonCheck.unity" },
			locationPathName = "Builds/" + apk,
			target = BuildTarget.Android,
			options = BuildOptions.None
		});

		Debug.Log($"NEONCHECK build {apk}: {report.summary.result}, {report.summary.totalErrors} errors");

		if (report.summary.result != BuildResult.Succeeded)
			EditorApplication.Exit(1);
	}

	#region Schemas

	// Random schemas, a third of them damaged, and a few large ones, with what they compile to here
	private static List<NeonCheck.SchemaCase> SchemaCases(System.Random random)
	{
		var texts = new List<string> { File.ReadAllText("Assets/Data/Monkey.uvjsonschema"), File.ReadAllText("Assets/Data/Example.uvjsonschema") };

		for (var i = 0; i < 4000; i++)
		{
			var builder = new StringBuilder();
			var budget = i % 100 == 0 ? 3000 : random.Next(1, 60);
			AppendSchema(builder, random, 0, ref budget, new List<string>());

			var text = builder.ToString();
			texts.Add(random.Next(3) < 2 ? Mutate(text, random) : text);
		}

		var cases = texts.Select(text => Encoding.UTF8.GetBytes(text))
			.Select(text => new NeonCheck.SchemaCase { Text = text, Expected = NeonCheck.CompileToSummary(text) }).ToList();

		var compiled = cases.Where(c => c.Expected.Contains(" bytes of keys, ")).ToList();
		Debug.Log($"NEONCHECK generated {cases.Count} schemas ({cases.Count - compiled.Count} failing in " +
		          $"{cases.Except(compiled).Select(c => c.Expected.Substring(0, Math.Min(30, c.Expected.Length))).Distinct().Count()} ways, " +
		          $"largest {cases.Max(c => c.Text.Length)} bytes)");

		return cases;
	}

	private static void AppendSchema(StringBuilder builder, System.Random random, int depth, ref int budget, List<string> anchors)
	{
		budget--;

		if (depth > 0 && anchors.Count > 0 && random.Next(7) == 0)
		{
			builder.Append("#ref(").Append(anchors[random.Next(anchors.Count)]).Append(')');
			return;
		}

		if (random.Next(8) == 0)
		{
			var name = Name(random) + anchors.Count;
			anchors.Add(name);
			builder.Append("#anchor(").Append(name).Append(") ");
		}

		var isLarge = budget > 500;

		switch (isLarge && depth < 5 ? random.Next(2) : depth >= 7 || budget <= 0 ? 2 + random.Next(5) : random.Next(7))
		{
			case 0:
				builder.Append(random.Next(3) == 0 ? "#flexible {" : "{");
				var keys = new HashSet<string>();

				for (var count = random.Next(0, isLarge ? 120 : 9); count > 0; count--)
				{
					var key = random.Next(12) == 0 ? AnyKeys[random.Next(AnyKeys.Length)] : Name(random);

					if (keys.Add(key) == false && random.Next(40) != 0)
						key += keys.Count;

					keys.Add(key);
					builder.Append(keys.Count > 1 && builder[builder.Length - 1] != '{' ? "," : "");
					Space(builder, random);
					builder.Append(random.Next(3) == 0 ? "#optional \"" : "\"").Append(key).Append("\":");
					Space(builder, random);
					AppendSchema(builder, random, depth + 1, ref budget, anchors);
				}

				Space(builder, random);
				builder.Append('}');
				break;
			case 1:
				if (random.Next(5) == 0)
				{
					builder.Append(random.Next(2) == 0
						? "#unique [ #string ]"
						: "#unique(id) [ { \"id\": #number, \"" + Name(random) + "\": #bool } ]");
					break;
				}

				builder.Append('[');
				Space(builder, random);
				AppendSchema(builder, random, depth + 1, ref budget, anchors);
				Space(builder, random);
				builder.Append(']');
				break;
			case 2:
				string[] others = { "#any", "#bool", "#nullable #bool", "#nullable #string", "#null" };
				builder.Append(others[random.Next(random.Next(20) == 0 ? 5 : 4)]);
				break;
			case 3:
				string[] strings = { "#string", "#string(empty: true)", "#string(empty: false)", "#string(min: 3, max: 32)", "#string(max:9)", "#string(min: 9, max: 3)" };
				builder.Append(strings[random.Next(random.Next(20) == 0 ? 6 : 5)]);
				break;
			case 4:
			case 5:
				var min = random.Next(3) == 0 ? -(long)random.Next() * random.Next(1, 1000000) : random.Next(-100, 100);
				builder.Append("#number");

				if (random.Next(8) == 0)
				{
					string[] unsigned = { "(min: 0, max: 18446744073709551615)", "(max:9223372036854775808,min:7)", "(min: 9223372036854775808, max: 9223372036854775900)",
						"(max: 18446744073709551615)", "(min: 0, max: 18446744073709551616)" };
					builder.Append(unsigned[random.Next(random.Next(20) == 0 ? 5 : 3)]);
					break;
				}

				if (random.Next(2) == 0)
					builder.Append(random.Next(3) == 0 ? $"(min: {min})" : $"(min: {min}, max: {min + random.Next(100000)})");
				break;
			default:
				string[] decimals = { "#decimal", "#decimal(min: 0.5)", "#decimal(min: -1.0e+10, max: 0)", "#decimal(max: 99.95)", "#decimal(min:-3.25,max:1e300)" };
				builder.Append(decimals[random.Next(decimals.Length)]);
				break;
		}
	}

	// Names that contain and overlap each other
	private static string Name(System.Random random)
	{
		string[] words = { "Use", "Style", "Name", "Color", "id", "max", "Max", "Level", "aa", "a", "_" };
		var name = "";

		for (var i = random.Next(1, 5); i > 0; i--)
			name += words[random.Next(words.Length)];

		return name;
	}

	#endregion

	#region Documents

	private static string RandomDocument(System.Random random, int budget)
	{
		var builder = new StringBuilder();
		AppendValue(builder, random, 0, ref budget, true);
		return builder.ToString();
	}

	private static void AppendValue(StringBuilder builder, System.Random random, int depth, ref int budget, bool root)
	{
		budget--;
		var kind = root ? random.Next(2) : depth >= 8 || budget <= 0 ? 2 + random.Next(4) : random.Next(6);

		switch (kind)
		{
			case 0:
			case 1:
				var isObject = kind == 0;
				builder.Append(isObject ? '{' : '[');

				for (var count = budget > 0 ? random.Next(0, 9) : 0; count > 0; count--)
				{
					if (isObject)
					{
						builder.Append('"').Append(Key(random)).Append("\":");
						Space(builder, random);
					}

					AppendValue(builder, random, depth + 1, ref budget, false);

					if (count > 1)
						builder.Append(',');

					Space(builder, random);
				}

				builder.Append(isObject ? '}' : ']');
				break;
			case 2:
				string[] pieces = { "a", "text", "Ж", "日本", "😀", " ", "\\\"", "\\\\", "\\n", "\\u00e9", "\\/", "é" };
				builder.Append('"');

				for (var i = random.Next(0, 8); i > 0; i--)
					builder.Append(pieces[random.Next(pieces.Length)]);

				builder.Append('"');
				break;
			case 3:
				string[] numbers = { "0", "-7", "123", "3.25", "-0.5e+3", "1E9", "99999999999999999999", "42" };
				builder.Append(numbers[random.Next(numbers.Length)]);
				break;
			default:
				string[] literals = { "true", "false", "null" };
				builder.Append(literals[random.Next(literals.Length)]);
				break;
		}
	}

	private static string Key(System.Random random)
	{
		string[] keys = { "id", "name", "tags", "ok", "x", "text", "n", "a", "_b", "key2" };
		return keys[random.Next(keys.Length)];
	}

	private static void Space(StringBuilder builder, System.Random random)
	{
		string[] spaces = { "", "", " ", "\n  ", "\t" };
		builder.Append(spaces[random.Next(spaces.Length)]);
	}

	private static string Mutate(string json, System.Random random)
	{
		if (json.Length == 0 || random.Next(2) == 0)
			return json;

		var at = random.Next(json.Length);
		const string units = "\"\\{}[],:-+.0159eEnutfx \t";

		switch (random.Next(4))
		{
			case 0:
				return json.Substring(0, at) + units[random.Next(units.Length)] + json.Substring(at + 1);
			case 1:
				return json.Remove(at, 1);
			case 2:
				return json.Insert(at, units[random.Next(units.Length)].ToString());
			default:
				return json.Substring(0, at);
		}
	}

	#endregion
}
