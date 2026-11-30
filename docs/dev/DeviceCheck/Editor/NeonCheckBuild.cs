using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Saesentsessis.Json.Schema;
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

	private static readonly string[] Schemas =
	{
		"#flexible {}",
		"[ #string ]",
		"[ { \"id\": #number(min: 0), \"name\": #string, \"tags\": [ #string ], \"ok\": #bool, #optional \"x\": #decimal } ]",
		"[ [ #number ] ]",
		"#flexible { \"text\": #string, #optional \"n\": #number }"
	};

	public static void Generate()
	{
		var random = new System.Random(20261130);
		var schemas = Schemas.ToList();
		schemas.Add(File.ReadAllText("Assets/root/Data/Monkey.uvjsonschema"));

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
		var monkey = File.ReadAllText("Assets/root/Data/Monkey.json");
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

		foreach (var schema in compiled)
			schema.Dispose();

		Directory.CreateDirectory("Assets/Resources");
		File.WriteAllBytes("Assets/Resources/neon_cases.bytes", NeonCheck.Write(schemas, cases));

		var failing = cases.Count(c => c.Code != JsonOperationError.None);
		var twoStage = cases.Count(c => c.Data.Length / (c.Kind == NeonCheck.Kind.StructuralUtf16 || c.Kind == NeonCheck.Kind.SchemaUtf16 ? 2 : 1) >= 128);
		Debug.Log($"NEONCHECK generated {cases.Count} cases ({failing} failing, {twoStage} of 128 units or more)");
	}

	private static void Add(List<NeonCheck.Case> cases, NeonCheck.Kind kind, int schema, byte[] data,
		List<Saesentsessis.Json.Schema.Runtime.NativeJsonSchema> compiled)
	{
		var c = new NeonCheck.Case { Kind = kind, Schema = schema, Data = data };
		var result = NeonCheck.Validate(c, compiled);

		c.Code = result.ErrorCode;
		c.Index = result.CharacterIndex;
		c.Metadata = result.ErrorMetadata;
		cases.Add(c);
	}

	public static void BuildArm64() => Build(AndroidArchitecture.ARM64, "neoncheck-arm64.apk");

	public static void BuildArmv7() => Build(AndroidArchitecture.ARMv7, "neoncheck-armv7.apk");

	private static void Build(AndroidArchitecture architecture, string apk)
	{
		var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
		new GameObject("NeonCheck").AddComponent<NeonCheck>();
		EditorSceneManager.SaveScene(scene, "Assets/NeonCheck.unity");

		PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, "com.saesentsessis.uvjsonneoncheck");
		PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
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
