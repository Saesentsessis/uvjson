using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// <c>.uvjsonschema</c> files through the real importer: references between files, the scope of names, what the
	/// file may contain, and that every failed import says why.
	/// </summary>
	public class SchemaImporterTests
	{
		private const string Folder = "Assets/UvjsonSchemaImporterTests";

		private readonly List<string> _errors = new();
		private readonly List<string> _warnings = new();

		[SetUp]
		public void SetUp()
		{
			Directory.CreateDirectory(Folder);
			AssetDatabase.Refresh();

			Application.logMessageReceived += OnLog;
		}

		[TearDown]
		public void TearDown()
		{
			Application.logMessageReceived -= OnLog;

			foreach (var guid in AssetDatabase.FindAssets("t:JsonSchemaDescriptor", new[] { Folder }))
				Resources.UnloadAsset(AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(guid)));

			AssetDatabase.DeleteAsset(Folder);
			_errors.Clear();
			_warnings.Clear();
		}

		#region The file

		[Test]
		public void ByteOrderMark_IsSkipped()
		{
			File.WriteAllBytes(PathOf("Main"), new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("[ #number ]")).ToArray());
			AssetDatabase.ImportAsset(PathOf("Main"));

			AssertValid("Main", "[1]");
			AssertInvalid("Main", "[true]");
		}

		[TestCase("")]
		[TestCase("  ")]
		[TestCase("[ #number ] ]")]
		[TestCase("#number #bool")]
		[TestCase("{ \"a\": #number }, { \"b\": #number }")]
		[TestCase("[ #number")]
		[TestCase("{ \"a\": #anchor(A")]
		[TestCase("{ \"a\": #typo }")]
		public void MalformedFile_IsAnError(string schemaText)
		{
			Import("Main", schemaText);

			Assert.IsNull(Load("Main"));
			Assert.IsNotEmpty(_errors, "The import failed without a word.");
		}

		[Test]
		public void UniqueElements_FailWithAReason()
		{
			Import("Main", "[ #unique [ [ #number ] ] ]");

			Assert.IsNull(Load("Main"));
			Assert.IsTrue(_errors.Any(error => error.Contains("'#unique' compares numbers") && error.Contains("(1:3): #unique")), string.Join("\n", _errors));
		}

		[Test]
		public void FixingAMalformedFile_ImportsIt()
		{
			Import("Main", "[ #number");
			Assert.IsNull(Load("Main"));

			Import("Main", "[ #number ]");
			AssertValid("Main", "[1]");
		}

		// The tags are found before the schema is compiled, by a separate scan
		[TestCase(1)]
		[TestCase(16)]
		[TestCase(17)]
		[TestCase(200)]
		public void ManyAnchorsAndReferences(int count)
		{
			var text = new StringBuilder("{ ");

			for (var i = 0; i < count; i++)
				text.Append($"\"a{i}\": #anchor(Name{i}) {{ \"k{i}\": #number }}, \"r{i}\": #ref(Name{i}), ");

			Import("Main", text.Append("\"end\": #bool }").ToString());

			var json = string.Concat(Enumerable.Range(0, count).Select(i => $"\"a{i}\":{{\"k{i}\":1}},\"r{i}\":{{\"k{i}\":2}},"));
			AssertValid("Main", "{" + json + "\"end\":true}");
			AssertInvalid("Main", "{" + json.Replace($"\"k{count - 1}\":2", $"\"k{count - 1}\":true") + "\"end\":true}");
		}

		#endregion

		#region References

		[Test]
		public void NewReference_IsListedAndWarnedAbout()
		{
			Import("Main", "{ \"a\": #ref(Other), \"b\": #anchor(Own) #number, \"c\": #ref(Own) }");

			CollectionAssert.AreEqual(new[] { "Other" }, Aliases("Main"));
			Assert.IsNull(Load("Main"));
			Assert.IsTrue(_warnings.Any(warning => warning.Contains("Other")));
		}

		// However close to the end of the file
		[TestCase("[ #ref(Other) ]", "[1]")]
		[TestCase("[#ref(Other)]", "[1]")]
		[TestCase("[#ref(O)]", "[1]")]
		[TestCase("#ref(O)", "1")]
		[TestCase("#ref(Other)", "1")]
		[TestCase("{\"a\":#ref(O)}", "{\"a\":1}")]
		public void Reference_ToAnotherFile(string schemaText, string valid)
		{
			var alias = schemaText.Contains("Other") ? "Other" : "O";

			Import("Target", "#number");
			Import("Main", schemaText);
			CollectionAssert.AreEqual(new[] { alias }, Aliases("Main"));

			Assign("Main", (alias, "Target"));
			AssertValid("Main", valid);
			AssertInvalid("Main", valid.Replace("1", "true"));
		}

		[TestCase("Position")]
		[TestCase("\u041F\u043E\u0437\u0438\u0446\u0438\u044F")]
		[TestCase("with space")]
		[TestCase("\U0001F600")]
		public void ReferenceName_CanBeAnyText(string alias)
		{
			Import("Target", "#number");
			Import("Main", $"[ #ref({alias}) ]");
			Assign("Main", (alias, "Target"));

			AssertValid("Main", "[1]");
		}

		// "email" and "qutebzyb" have the same hash
		[Test]
		public void ReferenceName_WithTheHashOfAnAnchor_IsAnotherFile()
		{
			Import("Target", "#number");
			Import("Main", "{ \"a\": #anchor(email) #bool, \"b\": #ref(qutebzyb), \"c\": #ref(email) }");
			CollectionAssert.AreEqual(new[] { "qutebzyb" }, Aliases("Main"));
			Assign("Main", ("qutebzyb", "Target"));

			AssertValid("Main", "{\"a\":true,\"b\":1,\"c\":false}");
			AssertInvalid("Main", "{\"a\":true,\"b\":true,\"c\":false}");
		}

		[Test]
		public void References_ThroughSeveralFiles()
		{
			Import("C", "{ \"c\": #number }");
			Import("B", "{ \"b\": #ref(C) }");
			Assign("B", ("C", "C"));
			Import("A", "{ \"a\": #ref(B), \"c\": #ref(C) }");
			Assign("A", ("B", "B"), ("C", "C"));

			AssertValid("A", "{\"a\":{\"b\":{\"c\":1}},\"c\":{\"c\":2}}");
			AssertInvalid("A", "{\"a\":{\"b\":{\"c\":true}},\"c\":{\"c\":2}}");
		}

		[Test]
		public void TwoNames_ForOneFile()
		{
			Import("Target", "#number");
			Import("Main", "{ \"a\": #ref(One), \"b\": #ref(Two) }");
			Assign("Main", ("One", "Target"), ("Two", "Target"));

			AssertValid("Main", "{\"a\":1,\"b\":2}");
			AssertInvalid("Main", "{\"a\":1,\"b\":true}");
		}

		[Test]
		public void ChangingAReferencedFile_ReimportsTheOthers()
		{
			Import("C", "#number");
			Import("B", "[ #ref(C) ]");
			Assign("B", ("C", "C"));
			Import("A", "{ \"a\": #ref(B) }");
			Assign("A", ("B", "B"));
			AssertValid("A", "{\"a\":[1]}");
			Resources.UnloadAsset(Load("A"));

			File.WriteAllText(PathOf("C"), "#bool");
			AssetDatabase.Refresh();

			AssertValid("A", "{\"a\":[true]}");
			AssertInvalid("A", "{\"a\":[1]}");
		}

		#endregion

		#region Symbols

		[Test]
		public void Symbols_NameAnchorsAndReferencedFiles()
		{
			Import("Target", "{ \"in\": #anchor(Inner) [ #bool ], \"on\": #ref(Inner) }");
			Import("Main", "{ \"a\": #ref(File), \"b\": #ref(File), \"c\": #anchor(Point) { \"x\": #number }, \"d\": #ref(Point) }");
			Assign("Main", ("File", "Target"));

			var schema = Load("Main");
			var symbols = AssetDatabase.LoadAllAssetsAtPath(PathOf("Main")).OfType<JsonSchemaSymbolsDataBlob>().Single();
			var text = JsonUtils.SchemaToString(in schema.RuntimeSchema, in symbols.Symbols);

			foreach (var name in new[] { "File", "Point", "Inner" })
			{
				StringAssert.Contains($"#anchor({name})", text);
				StringAssert.Contains($"#ref({name})", text);
			}

			StringAssert.DoesNotContain("Anchor_", text);
			Resources.UnloadAsset(symbols);
		}

		#endregion

		#region Scope of names

		// A name belongs to its file, whatever the files it refers to call theirs

		[Test]
		public void Anchor_CanHaveTheNameOfOneInAReferencedFile()
		{
			Import("Target", "{ \"t\": #anchor(Point) #bool, \"u\": #ref(Point) }");
			Import("Main", "{ \"a\": #ref(Target), \"b\": #anchor(Point) #number, \"c\": #ref(Point) }");
			Assign("Main", ("Target", "Target"));

			AssertValid("Main", "{\"a\":{\"t\":true,\"u\":true},\"b\":1,\"c\":2}");
			AssertInvalid("Main", "{\"a\":{\"t\":true,\"u\":true},\"b\":1,\"c\":true}");
		}

		[Test]
		public void Reference_CanHaveTheNameOfAnAnchorInItsFile()
		{
			Import("Target", "#anchor(Position) { \"x\": #number }");
			Import("Main", "[ #ref(Position) ]");
			Assign("Main", ("Position", "Target"));

			AssertValid("Main", "[{\"x\":1}]");
		}

		[Test]
		public void SameName_ForDifferentFiles()
		{
			Import("Number", "#number");
			Import("Bool", "#bool");
			Import("Inner", "[ #ref(Item) ]");
			Assign("Inner", ("Item", "Bool"));
			Import("Main", "{ \"a\": #ref(Item), \"b\": #ref(Inner) }");
			Assign("Main", ("Item", "Number"), ("Inner", "Inner"));

			AssertValid("Main", "{\"a\":1,\"b\":[true]}");
			AssertInvalid("Main", "{\"a\":true,\"b\":[true]}");
			AssertInvalid("Main", "{\"a\":1,\"b\":[1]}");
		}

		// Only the Inner file names it, so nothing in Main may use it
		[Test]
		public void Name_OfAnotherFile_IsUnresolved()
		{
			Import("Inner", "[ #anchor(Hidden) #bool ]");
			Import("Main", "{ \"a\": #ref(Inner), \"b\": #ref(Hidden) }");

			CollectionAssert.AreEquivalent(new[] { "Inner", "Hidden" }, Aliases("Main"));
			Assign("Main", ("Inner", "Inner"));
			Assert.IsNull(Load("Main"));
		}

		#endregion

		#region Failures

		[Test]
		public void BrokenReferencedFiles_AreAllReported()
		{
			Import("First", "{ \"a\": #anchor(X) #number, \"b\": #anchor(Y) #number }");
			Import("Second", "#number");
			Import("Main", "{ \"a\": #ref(First), \"b\": #ref(Second) }");
			Assign("Main", ("First", "First"), ("Second", "Second"));
			AssertValid("Main", "{\"a\":{\"a\":1,\"b\":1},\"b\":1}");
			Resources.UnloadAsset(Load("Main"));
			_errors.Clear();

			File.WriteAllText(PathOf("First"), "{ \"a\": #anchor(X) #number, \"b\": #anchor(Y) #typo }");
			File.WriteAllText(PathOf("Second"), "{ \"a\": #typo }");
			AssetDatabase.Refresh();

			Assert.IsNull(Load("Main"));
			Assert.IsTrue(_errors.Any(error => error.Contains("[First, used by Main]")), string.Join("\n", _errors));
			Assert.IsTrue(_errors.Any(error => error.Contains("[Second, used by Main]")), string.Join("\n", _errors));
			Assert.IsFalse(_errors.Any(error => error.Contains("Exception")), string.Join("\n", _errors));
		}

		[Test]
		public void DeletedReferencedFile_IsReported()
		{
			Import("Target", "#number");
			Import("Main", "[ #ref(Target) ]");
			Assign("Main", ("Target", "Target"));
			AssertValid("Main", "[1]");
			Resources.UnloadAsset(Load("Main"));
			_errors.Clear();
			_warnings.Clear();

			AssetDatabase.DeleteAsset(PathOf("Target"));
			AssetDatabase.ImportAsset(PathOf("Main"), ImportAssetOptions.ForceUpdate);

			Assert.IsNull(Load("Main"));
			Assert.IsNotEmpty(_errors.Concat(_warnings), "The import failed without a word.");
		}

		[Test]
		public void ReferenceToAnAssetOfAnotherKind_IsReported()
		{
			var other = ScriptableObject.CreateInstance<JsonSchemaDataBlob>();
			AssetDatabase.CreateAsset(other, Folder + "/Other.asset");
			Import("Main", "[ #ref(Other) ]");
			_errors.Clear();
			AssignAsset("Main", ("Other", other));

			Assert.IsNull(Load("Main"));
			Assert.IsNotEmpty(_errors, "The import failed without a word.");
		}

		// The Inspector doesn't get there, because a schema that fails to import can't be picked. A merge or a copied
		// .meta file does
		[Test, Timeout(30000)]
		public void FilesThatReferToEachOther_AreReported()
		{
			Import("Placeholder", "#number");
			Import("B", "[ #ref(A) ]");
			Assign("B", ("A", "Placeholder"));
			Import("A", "{ #optional \"b\": #ref(B) }");
			Assign("A", ("B", "B"));
			AssertValid("A", "{\"b\":[1]}");
			_errors.Clear();

			Repoint("B", "Placeholder", "A");

			Assert.IsNull(Load("A"));
			Assert.IsNull(Load("B"));
			Assert.IsTrue(_errors.Any(error => error.Contains("leads back")), string.Join("\n", _errors));
		}

		[Test, Timeout(30000)]
		public void FileThatRefersToItself_IsReported()
		{
			Import("Placeholder", "#number");
			Import("Main", "{ #optional \"next\": #ref(Self) }");
			Assign("Main", ("Self", "Placeholder"));
			_errors.Clear();

			Repoint("Main", "Placeholder", "Main");

			Assert.IsNull(Load("Main"));
			Assert.IsTrue(_errors.Any(error => error.Contains("leads back")), string.Join("\n", _errors));
		}

		// Such an entry can't be resolved. It once kept the scan of the .meta file from ever ending
		[Test, Timeout(30000)]
		public void MetaFile_WithAnEmptyGuid_IsReported()
		{
			Import("Placeholder", "#number");
			Import("Main", "[ #ref(Other) ]");
			Assign("Main", ("Other", "Placeholder"));
			_errors.Clear();
			_warnings.Clear();

			var meta = PathOf("Main") + ".meta";
			File.WriteAllText(meta, File.ReadAllText(meta).Replace(AssetDatabase.AssetPathToGUID(PathOf("Placeholder")), new string('0', 32)));
			AssetDatabase.Refresh();

			Assert.IsNull(Load("Main"));
			Assert.IsTrue(_errors.Concat(_warnings).Any(message => message.Contains("Other")));
		}

		#endregion

		private void OnLog(string message, string stackTrace, LogType type)
		{
			if (type == LogType.Warning)
				_warnings.Add(message);
			else if (type != LogType.Log)
				_errors.Add(message);
		}

		private static string PathOf(string name) => $"{Folder}/{name}.uvjsonschema";

		private static JsonSchemaDescriptor Load(string name) => AssetDatabase.LoadAssetAtPath<JsonSchemaDescriptor>(PathOf(name));

		private static void Import(string name, string schemaText)
		{
			// Import errors are what some tests check. The others fail on the missing schema
			LogAssert.ignoreFailingMessages = true;

			File.WriteAllText(PathOf(name), schemaText);
			AssetDatabase.ImportAsset(PathOf(name), ImportAssetOptions.ForceUpdate);
		}

		private static string[] Aliases(string name)
		{
			using var serialized = new SerializedObject(AssetImporter.GetAtPath(PathOf(name)));
			var references = serialized.FindProperty("references");

			return Enumerable.Range(0, references.arraySize)
				.Select(i => references.GetArrayElementAtIndex(i).FindPropertyRelative("alias").stringValue).ToArray();
		}

		private static void Assign(string name, params (string Alias, string Target)[] targets)
		{
			AssignAsset(name, targets.Select(target => (target.Alias, Load(target.Target))).ToArray());
		}

		// What the Inspector does: the importer has listed the names, the user picks the files
		private static void AssignAsset(string name, params (string Alias, JsonSchemaDescriptor Target)[] targets)
		{
			var importer = AssetImporter.GetAtPath(PathOf(name));

			using (var serialized = new SerializedObject(importer))
			{
				var references = serialized.FindProperty("references");

				foreach (var (alias, target) in targets)
				{
					var element = Enumerable.Range(0, references.arraySize).Select(i => references.GetArrayElementAtIndex(i))
						.FirstOrDefault(e => e.FindPropertyRelative("alias").stringValue == alias);

					Assert.IsNotNull(element, $"The importer didn't list \"{alias}\".");
					element.FindPropertyRelative("target").objectReferenceValue = target;
				}

				serialized.ApplyModifiedPropertiesWithoutUndo();
			}

			importer.SaveAndReimport();
		}

		private static void Repoint(string name, string from, string to)
		{
			var meta = PathOf(name) + ".meta";
			var text = File.ReadAllText(meta);
			var guid = AssetDatabase.AssetPathToGUID(PathOf(from));

			StringAssert.Contains(guid, text);
			File.WriteAllText(meta, text.Replace(guid, AssetDatabase.AssetPathToGUID(PathOf(to))));
			AssetDatabase.Refresh();
		}

		private void AssertValid(string name, string json) => Assert.AreEqual(JsonOperationError.None, Validate(name, json), json);

		private void AssertInvalid(string name, string json) => Assert.AreNotEqual(JsonOperationError.None, Validate(name, json), json);

		private JsonOperationError Validate(string name, string json)
		{
			var schema = Load(name);
			Assert.IsNotNull(schema, $"{name} wasn't imported:\n" + string.Join("\n", _errors.Concat(_warnings)));

			var view = schema.RuntimeSchema.AsView();
			using var context = JsonValidationContext.ForSchema(view, JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);
			var copy = context;

			JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(json), view, JsonValidationOptions.None, ref copy, out var result);

			return result.ErrorCode;
		}
	}
}
