using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Utils;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// Imported schema assets: that every way an asset goes away or changes frees its native schema, and that the
	/// symbols asset and <see cref="JsonUtils"/>.SchemaToString name the right keys.
	/// </summary>
	public class SchemaAssetTests
	{
		private const string AssetPath = "Assets/UvjsonSchemaAssetTests.uvjsonschema";

		private NativeLeakDetectionMode _leakDetectionMode;

		[SetUp]
		public void SetUp()
		{
			_leakDetectionMode = NativeLeakDetection.Mode;
			NativeLeakDetection.Mode = NativeLeakDetectionMode.Enabled;
		}

		[TearDown]
		public void TearDown()
		{
			NativeLeakDetection.Mode = _leakDetectionMode;
			AssetDatabase.DeleteAsset(AssetPath);
		}

		#region Native memory

		[Test]
		public void LeakCheck_SeesALeak()
		{
			UnsafeUtility.ForgiveLeaks();
			var array = new NativeArray<int>(1, Allocator.Persistent);
			var leaks = UnsafeUtility.CheckForLeaks();
			array.Dispose();

			Assert.AreEqual(1, leaks);
		}

		[Test]
		public void CompilingText_FreesEverything()
		{
			AssertNoLeaks(() => TestUtils.CompileSchema("{ \"a\": #number, \"b\": [ #ref(B) ], \"c\": #anchor(B) #bool }").Dispose());
		}

		[Test]
		public void CompilingInvalidText_FreesEverything()
		{
			AssertNoLeaks(() => Assert.Throws<InvalidDataException>(() => TestUtils.CompileSchema("{ \"a\": #nothing }")));
		}

		[Test]
		public void UnloadedAsset_FreesItsSchema()
		{
			AssertNoLeaks(() => Resources.UnloadAsset(Import("{ \"a\": #number }")));
		}

		[Test]
		public void DestroyedAsset_FreesItsSchema()
		{
			var data = ReadData(Import("{ \"a\": #number }", false));

			AssertNoLeaks(() =>
			{
				var asset = ScriptableObject.CreateInstance<JsonSchemaDataBlob>();
				asset.InjectData(data);
				CollectionAssert.AreEqual(new[] { "a" }, KeysOf(in asset.RuntimeSchema));

				UnityEngine.Object.DestroyImmediate(asset);
			});
		}

		[Test]
		public void ReimportedAsset_FreesTheOldSchemaAndServesTheNewOne()
		{
			AssertNoLeaks(() =>
			{
				var asset = Import("{ \"a\": #number }");
				CollectionAssert.AreEqual(new[] { "a" }, KeysOf(in asset.RuntimeSchema));

				File.WriteAllText(AssetPath, "{ \"b\": #number, \"c\": #bool }");
				AssetDatabase.ImportAsset(AssetPath);
				CollectionAssert.AreEqual(new[] { "b", "c" }, KeysOf(in asset.RuntimeSchema));

				Resources.UnloadAsset(asset);
			});
		}

		[Test]
		public void InjectData_IntoALiveAsset_FreesTheOldSchemaAndServesTheNewOne()
		{
			var data = ReadData(Import("{ \"a\": #number }", false));
			var otherData = ReadData(Import("{ \"b\": #number, \"c\": #bool }", false));

			AssertNoLeaks(() =>
			{
				var asset = ScriptableObject.CreateInstance<JsonSchemaDataBlob>();
				asset.InjectData(data);
				CollectionAssert.AreEqual(new[] { "a" }, KeysOf(in asset.RuntimeSchema));

				asset.InjectData(otherData);
				CollectionAssert.AreEqual(new[] { "b", "c" }, KeysOf(in asset.RuntimeSchema));

				UnityEngine.Object.DestroyImmediate(asset);
			});
		}

		[Test]
		public void SymbolsInjectData_IntoALiveAsset_FreesTheOldSymbolsAndServesTheNewOnes()
		{
			var data = ReadData(ImportSymbols("#anchor(first) { \"a\": #number }"));
			var otherData = ReadData(ImportSymbols("#anchor(second) { \"a\": #number }"));

			AssertNoLeaks(() =>
			{
				var asset = ScriptableObject.CreateInstance<JsonSchemaSymbolsDataBlob>();
				asset.InjectData(data);
				Assert.AreEqual("first", NameOf("first", asset));

				asset.InjectData(otherData);
				Assert.IsNull(NameOf("first", asset));
				Assert.AreEqual("second", NameOf("second", asset));

				UnityEngine.Object.DestroyImmediate(asset);
			});
		}

		private static void AssertNoLeaks(Action action)
		{
			// Once before counting, so that anything created only the first time isn't counted
			action();
			UnsafeUtility.ForgiveLeaks();
			action();

			Assert.AreEqual(0, UnsafeUtility.CheckForLeaks());
		}

		#endregion

		#region Names

		// The names outgrow the importer's initial 128 bytes several times over
		[TestCase(4)]
		[TestCase(20)]
		[TestCase(300)]
		public void Symbols_HoldEveryName(int count)
		{
			var names = Enumerable.Range(0, count).Select(i => $"node_with_a_long_name_{i}").ToArray();
			var symbols = ImportSymbols("{ " + string.Join(", ", names.Select((name, i) => $"\"key{i}\": #anchor({name}) [ #number(max: {i}) ]")) + " }");

			foreach (var name in names)
				Assert.AreEqual(name, NameOf(name, symbols));
		}

		// Two counts, two ranges, two nodes, and the text of one name. The names of properties are in the schema only
		[TestCase("{ \"first\": #anchor(Style) [ #number ], \"second\": #anchor(UseStyle) [ #bool ] }")]
		[TestCase("{ \"first\": #anchor(UseStyle) [ #number ], \"second\": #anchor(Style) [ #bool ] }")]
		public void Symbols_HoldTheNamesOfNodesOnly(string text)
		{
			var symbols = ImportSymbols(text);

			Assert.AreEqual(8 + 2 * 8 + 2 * 8 + "UseStyle".Length, symbols.ByteSize);
			Assert.AreEqual("Style", NameOf("Style", symbols));
			Assert.AreEqual("UseStyle", NameOf("UseStyle", symbols));
			Assert.IsNull(NameOf("first", symbols));

			var schema = AssetDatabase.LoadAssetAtPath<JsonSchemaDataBlob>(AssetPath);
			CollectionAssert.AreEquivalent(new[] { "first", "second" }, KeysOf(in schema.RuntimeSchema));
		}

		// Two pairs of nodes, and names with the same hash
		[Test]
		public void Symbols_TellNamesWithTheSameHashApart()
		{
			var symbols = ImportSymbols("{ \"a\": #anchor(email) [ #number ], \"b\": #anchor(qutebzyb) [ #bool ] }").Symbols;
			var schema = AssetDatabase.LoadAssetAtPath<JsonSchemaDataBlob>(AssetPath).RuntimeSchema;

			foreach (var (key, name) in new[] { (0, "email"), (1, "qutebzyb") })
			{
				Assert.IsTrue(symbols.NodeToRangeMap.TryGetValue(schema.Properties[key].NodeIndex, out var range));
				Assert.AreEqual(name, Encoding.UTF8.GetString(symbols.Get(range).ToArray()));
			}
		}

		[Test]
		public void Symbols_WithoutNames_AreThereToo()
		{
			var symbols = ImportSymbols("{ \"a\": #number }");

			Assert.AreEqual(8, symbols.ByteSize);
			Assert.AreEqual(0, symbols.Symbols.HashToRangeMap.Count);
			Assert.AreEqual(0, symbols.Symbols.Text.Length);
		}

		// "email" and "qutebzyb" have the same hash
		[Test]
		public void SchemaToString_TellsKeysWithTheSameHashApart()
		{
			const string text = "{ \"email\": #number, #optional \"qutebzyb\": #bool }";
			using var schema = TestUtils.CompileSchema(text);
			var symbols = ImportSymbols(text);

			foreach (var json in new[]
			         {
				         JsonUtils.SchemaToString(in schema, null, null),
				         JsonUtils.SchemaToString(in schema, in symbols.Symbols)
			         })
			{
				StringAssert.Contains("\"email\": ", json);
				StringAssert.Contains("\"qutebzyb\": ", json);
			}
		}

		[Test]
		public void SchemaToString_SeparatesEveryProperty()
		{
			const string text = "{ \"a\": #number, \"b\": { \"c\": #any }, #optional \"d\": #bool, #optional \"e\": #any }";
			const string expected = "{\"a\":#number,\"b\":{\"c\":#any},#optional\"d\":#bool,#optional\"e\":#any}";
			using var schema = TestUtils.CompileSchema(text);
			var symbols = ImportSymbols(text);

			Assert.AreEqual(expected, PlainText(JsonUtils.SchemaToString(in schema, null, null)));
			Assert.AreEqual(expected, PlainText(JsonUtils.SchemaToString(in schema, in symbols.Symbols)));
		}

		private static string PlainText(string richText) => Regex.Replace(richText, "<[^>]*>|\\s", "");

		#endregion

		private static JsonSchemaDataBlob Import(string schemaText, bool createSchema = true)
		{
			File.WriteAllText(AssetPath, schemaText);
			AssetDatabase.ImportAsset(AssetPath);

			var asset = AssetDatabase.LoadAssetAtPath<JsonSchemaDataBlob>(AssetPath);

			if (createSchema)
				Assert.IsTrue(asset.RuntimeSchema.IsCreated);

			return asset;
		}

		private static JsonSchemaSymbolsDataBlob ImportSymbols(string schemaText)
		{
			Import(schemaText, false);

			var importer = AssetImporter.GetAtPath(AssetPath);

			using (var serialized = new SerializedObject(importer))
			{
				serialized.FindProperty("produceSymbolsAsset").boolValue = true;
				serialized.ApplyModifiedPropertiesWithoutUndo();
			}

			importer.SaveAndReimport();

			return AssetDatabase.LoadAllAssetsAtPath(AssetPath).OfType<JsonSchemaSymbolsDataBlob>().Single();
		}

		private static string NameOf(string name, JsonSchemaSymbolsDataBlob asset)
		{
			ref readonly var symbols = ref asset.Symbols;

			return symbols.HashToRangeMap.TryGetValue(StringUtils.CalculateFNV1aHash(name), out var range)
				? Encoding.UTF8.GetString(symbols.Get(range).ToArray())
				: null;
		}

		private static List<string> KeysOf(in NativeJsonSchema schema)
		{
			var text = schema.Keys.ToArray();

			return schema.Properties.ToArray()
				.Select(property => Encoding.UTF8.GetString(text, property.KeyOffset, property.KeyLength)).ToList();
		}

		private static byte[] ReadData(ScriptableObject asset)
		{
			using var serialized = new SerializedObject(asset);
			var property = serialized.FindProperty("data");
			var data = new byte[property.arraySize];

			for (var i = 0; i < data.Length; i++)
				data[i] = (byte)property.GetArrayElementAtIndex(i).intValue;

			return data;
		}
	}
}
