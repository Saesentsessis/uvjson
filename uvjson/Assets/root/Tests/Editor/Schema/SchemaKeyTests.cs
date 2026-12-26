using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Compiler;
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
	/// Keys are matched by their text: how a schema stores it, and that both schema validators (single-pass for short
	/// inputs, two-stage for long ones) tell keys apart whatever their hashes.
	/// </summary>
	public class SchemaKeyTests
	{
		// Different keys with the same 32-bit hash
		private const string Key = "email";
		private const string Collision = "qutebzyb";

		// Enough copies for the two-stage validator
		private const int ManyCopies = 24;

		private const string AssetPath = "Assets/UvjsonSchemaKeyTests.uvjsonschema";

		private const string ImportedText =
			"[ { \"_id\": #string, \"name\": #string, \"tags\": [ #string ], \"friends\": [ { \"id\": #number, \"name\": #string } ], \"favoriteFruit\": #string } ]";

		[TearDown]
		public void TearDown()
		{
			var asset = AssetDatabase.LoadMainAssetAtPath(AssetPath);

			if (asset == null)
				return;

			// Deleting an asset doesn't free its native memory
			Resources.UnloadAsset(asset);
			AssetDatabase.DeleteAsset(AssetPath);
		}

		[Test]
		public void CollidingKeys_ShareTheHash()
		{
			Assert.AreEqual(StringUtils.CalculateFNV1aHash(Key), StringUtils.CalculateFNV1aHash(Collision));
		}

		#region Matching

		[TestCase(1)]
		[TestCase(ManyCopies)]
		public void UndeclaredKey_WithADeclaredKeysHash_IsRejected(int copies)
		{
			AssertAll("{ \"email\": #number }", "{\"email\":1}", copies, JsonOperationError.None);
			AssertAll("{ \"email\": #number }", "{\"qutebzyb\":1}", copies, JsonOperationError.UndeclaredObjectKey);
			AssertAll("{ #optional \"email\": #number }", "{\"qutebzyb\":1}", copies, JsonOperationError.UndeclaredObjectKey);
		}

		[TestCase(1)]
		[TestCase(ManyCopies)]
		public void AdditionalKey_WithADeclaredKeysHash_IsAdditional(int copies)
		{
			const string schema = "#flexible { \"email\": #number }";

			AssertAll(schema, "{\"email\":1,\"qutebzyb\":true}", copies, JsonOperationError.None);
			AssertAll(schema, "{\"qutebzyb\":true,\"email\":1}", copies, JsonOperationError.None);
			AssertAll(schema, "{\"qutebzyb\":1}", copies, JsonOperationError.MissingRequiredFields);
		}

		[TestCase(1)]
		[TestCase(ManyCopies)]
		public void DeclaredKeys_WithTheSameHash_AreToldApart(int copies)
		{
			const string schema = "{ \"email\": #number, \"qutebzyb\": #bool }";

			AssertAll(schema, "{\"email\":1,\"qutebzyb\":true}", copies, JsonOperationError.None);
			AssertAll(schema, "{\"qutebzyb\":true,\"email\":1}", copies, JsonOperationError.None);
			AssertAll(schema, "{\"email\":true,\"qutebzyb\":1}", copies, JsonOperationError.ValueIsNotANumber);
			AssertAll(schema, "{\"email\":1,\"email\":1}", copies, JsonOperationError.DuplicateObjectKey);
			AssertAll(schema, "{\"qutebzyb\":true}", copies, JsonOperationError.MissingRequiredFields);
		}

		[Test]
		public void EveryKeyLength_MatchesOnlyItsOwnText([Values(1, ManyCopies)] int copies)
		{
			// Across the 4- and 8-unit loads of the comparison, their overlaps and their loops
			for (var length = 1; length <= 41; length++)
			{
				var key = new string(Enumerable.Range(0, length).Select(i => (char)('a' + i % 26)).ToArray());
				var schemaText = $"{{ \"{key}\": #number }}";

				using var schema = TestUtils.CompileSchema($"[ {schemaText} ]");

				AssertAll(in schema, $"{{\"{key}\":1}}", copies, JsonOperationError.None);
				AssertAll(in schema, $"{{\"{key}x\":1}}", copies, JsonOperationError.UndeclaredObjectKey);

				if (length > 1)
					AssertAll(in schema, $"{{\"{key.Substring(0, length - 1)}\":1}}", copies,
						JsonOperationError.UndeclaredObjectKey);

				for (var i = 0; i < length; i++)
				{
					var other = key.Substring(0, i) + '_' + key.Substring(i + 1);

					AssertAll(in schema, $"{{\"{other}\":1}}", copies, JsonOperationError.UndeclaredObjectKey);
				}
			}
		}

		// The low bytes spell the key, so narrowing the units would match it
		[TestCase(1)]
		[TestCase(ManyCopies)]
		public void Utf16Key_WithTheSameLowBytes_IsNotTheKey(int copies)
		{
			using var schema = TestUtils.CompileSchema("[ { \"email\": #number } ]");

			foreach (var index in Enumerable.Range(0, Key.Length))
			{
				var units = Key.ToCharArray();
				units[index] = (char)(units[index] | 0x0100);

				var document = Document($"{{\"{new string(units)}\":1}}", copies);

				Assert.AreEqual(JsonOperationError.UndeclaredObjectKey, ValidateUtf16(in schema, document));
			}
		}

		#endregion

		#region Storage

		[Test]
		public void KeyBlock_HoldsEachKeyOnce()
		{
			using var schema = TestUtils.CompileSchema(
				"{ \"id\": #number, \"email\": { \"id\": #bool, \"qutebzyb\": #any }, \"qutebzyb\": { \"email\": #string } }");

			Assert.AreEqual("id" + Collision + Key, Encoding.UTF8.GetString(schema.Keys.ToArray()));
			CollectionAssert.AreEquivalent(new[] { "id", Key, Collision, "id", Collision, Key }, KeysOf(in schema));
		}

		// Hashes picked so that the slot after a taken one is another entry's own, also across the end of the table
		[Test]
		public void IndexTable_WithCollidingHashes_KeepsEveryEntryApart()
		{
			var table = new SchemaIndexTable(1, Allocator.Persistent);
			var hashes = new uint[] { 7u << 28, 7u << 28, 8u << 28, 7u << 28, uint.MaxValue, uint.MaxValue, 0, 15u << 28, 0, 7 }.Concat(Enumerable.Range(0, 200).Select(i => (uint)(i % 90 * 7))).ToArray();

			for (var i = 0; i < hashes.Length; i++)
			{
				table.Add(hashes[i], i);

				// Growing moves all of them
				for (var j = 0; j <= i; j++)
					CollectionAssert.AreEquivalent(Enumerable.Range(0, i + 1).Where(k => hashes[k] == hashes[j]), IndicesOf(in table, hashes[j]));
			}

			CollectionAssert.IsEmpty(IndicesOf(in table, 12345));
			table.Dispose();
		}

		private static List<int> IndicesOf(in SchemaIndexTable table, uint hash)
		{
			var indices = new List<int>();

			for (var slot = table.Start(hash); table.MoveNext(ref slot, hash, out var index);)
				indices.Add(index);

			return indices;
		}

		// Every length has its own way to be compared, and keys can differ in any one byte
		[Test]
		public void KeyTable_FindsEveryKeyAgain()
		{
			var texts = new HashSet<string> { "" };

			for (var length = 1; length <= 40; length++)
			{
				var text = new string('a', length);
				texts.Add(text);

				for (var i = 0; i < length; i++)
					texts.Add(text.Remove(i, 1).Insert(i, "b"));
			}

			var keys = new NativeList<byte>(Allocator.Persistent);
			var table = new SchemaKeyTable(1, Allocator.Persistent);

			try
			{
				var properties = texts.Select(text => table.CreateProperty(ref keys, Encoding.UTF8.GetBytes(text), 5)).ToArray();

				Assert.AreEqual(texts.Count, table.Count);
				CollectionAssert.AllItemsAreUnique(properties.Select(property => property.KeyOffset));
				CollectionAssert.AreEqual(texts, properties.Select(property => Encoding.UTF8.GetString(keys.AsArray().Slice(property.KeyOffset, property.KeyLength).ToArray())));
				CollectionAssert.AreEqual(properties, texts.Select(text => table.CreateProperty(ref keys, Encoding.UTF8.GetBytes(text), 5)));
				Assert.AreEqual(texts.Sum(text => Math.Max(text.Length, 1)), keys.Length);
			}
			finally
			{
				table.Dispose();
				keys.Dispose();
			}
		}

		// Same hashes and same child nodes: only the text differs
		[Test]
		public void ObjectsWithDifferentKeysOfTheSameHash_DoNotShareANode()
		{
			using var schema = TestUtils.CompileSchema(
				"{ \"a\": { \"email\": #number }, \"b\": { \"qutebzyb\": #number } }");

			AssertAll(in schema, "{\"a\":{\"email\":1},\"b\":{\"qutebzyb\":1}}", 0, JsonOperationError.None);
			AssertAll(in schema, "{\"a\":{\"qutebzyb\":1},\"b\":{\"email\":1}}", 0, JsonOperationError.UndeclaredObjectKey);
		}

		[Test]
		public unsafe void KeyBlock_IsPadded()
		{
			using var text = TestUtils.CompileSchema("{ \"a\": #number }");

			foreach (var view in new[] { text.AsView(), ImportSchema().RuntimeSchema.AsView() })
			{
				Assert.Greater(view.KeyByteCount, 0);

				for (var i = 0; i < NativeJsonSchema.KeyPaddingBytes; i++)
					Assert.AreEqual(0, view.Keys[view.KeyByteCount + i]);
			}
		}

		[Test]
		public void ViewWithoutKeys_IsRejected()
		{
			using var schema = TestUtils.CompileSchema("{ \"a\": #number }");

			unsafe
			{
				var view = schema.AsView();
				var withoutKeys = new JsonSchemaView(view.Nodes, view.NodeCount, view.Properties, view.PropertyCount, null, 0);
				using var context = new JsonValidationContext(8, Allocator.Persistent);
				var mutableContext = context;

				JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes("{\"a\":1}"), withoutKeys,
					JsonValidationOptions.None, ref mutableContext, out var result);

				Assert.AreEqual(JsonOperationError.InvalidSchemaView, result.ErrorCode);
			}
		}

		[Test]
		public void ImportedAsset_StoresTheKeysAfterTheProperties()
		{
			var asset = ImportSchema();
			ref readonly var schema = ref asset.RuntimeSchema;
			var keys = KeysOf(in schema);

			CollectionAssert.IsSubsetOf(new[] { "_id", "favoriteFruit", "friends", "name" }, keys);

			// "id" is inside "_id", and "tags" starts with the end of "favoriteFruit"
			var stored = keys.Distinct().Where(key => keys.All(other => other == key || other.Contains(key) == false));
			Assert.Less(schema.Keys.Length, stored.Sum(key => key.Length));

			using var serialized = new SerializedObject(asset);

			Assert.AreEqual(16 + schema.Nodes.Length * 24 + schema.Properties.Length * 16 + schema.Keys.Length,
				serialized.FindProperty("data").arraySize);
		}

		[Test]
		public void InjectData_IntoALiveAsset_ReplacesItsSchema()
		{
			var asset = ScriptableObject.CreateInstance<JsonSchemaDataBlob>();

			try
			{
				asset.InjectData(ReadData(ImportSchema()));
				Assert.Greater(asset.RuntimeSchema.Keys.Length, 0);

				// One #any node: a header and 24 bytes
				var data = new byte[16 + 24];
				data[0] = 1;
				BitConverter.GetBytes(JsonSchemaDataBlob.Header.CurrentFormat).CopyTo(data, 12);
				asset.InjectData(data);

				Assert.AreEqual(1, asset.RuntimeSchema.Nodes.Length);
				Assert.AreEqual(0, asset.RuntimeSchema.Keys.Length);
			}
			finally
			{
				UnityEngine.Object.DestroyImmediate(asset);
			}
		}

		[TestCase(12, Description = "Another format")]
		[TestCase(0, Description = "A node count that doesn't fit the data")]
		public void AssetOfAnotherFormat_IsAnErrorNotAMisreadSchema(int changedByte)
		{
			var data = ReadData(ImportSchema());
			data[changedByte]++;
			AssertUnreadable(data);
		}

		[Test]
		public void AssetWithoutData_IsAnError()
		{
			AssertUnreadable(null);
			AssertUnreadable(Array.Empty<byte>());
		}

		private static void AssertUnreadable(byte[] data)
		{
			var asset = ScriptableObject.CreateInstance<JsonSchemaDataBlob>();

			try
			{
				asset.InjectData(data);
				LogAssert.Expect(LogType.Error, new Regex("another version of the package"));

				Assert.IsFalse(asset.RuntimeSchema.IsCreated);
			}
			finally
			{
				UnityEngine.Object.DestroyImmediate(asset);
			}
		}

		#endregion

		private static JsonSchemaDataBlob ImportSchema()
		{
			File.WriteAllText(AssetPath, ImportedText);
			AssetDatabase.ImportAsset(AssetPath);

			return AssetDatabase.LoadAssetAtPath<JsonSchemaDataBlob>(AssetPath);
		}

		private static byte[] ReadData(JsonSchemaDataBlob asset)
		{
			using var serialized = new SerializedObject(asset);
			var property = serialized.FindProperty("data");
			var data = new byte[property.arraySize];

			for (var i = 0; i < data.Length; i++)
				data[i] = (byte)property.GetArrayElementAtIndex(i).intValue;

			return data;
		}

		private static List<string> KeysOf(in NativeJsonSchema schema)
		{
			var text = schema.Keys.ToArray();

			return schema.Properties.ToArray()
				.Select(property => Encoding.UTF8.GetString(text, property.KeyOffset, property.KeyLength)).ToList();
		}

		private static void AssertAll(string schemaText, string json, int copies, JsonOperationError expected)
		{
			using var schema = TestUtils.CompileSchema($"[ {schemaText} ]");

			AssertAll(in schema, json, copies, expected);
		}

		private static void AssertAll(in NativeJsonSchema schema, string json, int copies, JsonOperationError expected)
		{
			var document = copies == 0 ? json : Document(json, copies);

			Assert.AreEqual(expected, ValidateUtf8(in schema, document), $"UTF-8 {json} x {copies}");
			Assert.AreEqual(expected, ValidateUtf16(in schema, document), $"UTF-16 {json} x {copies}");
		}

		private static string Document(string json, int copies) =>
			"[" + string.Join(",", Enumerable.Repeat(json, copies)) + "]";

		private static JsonOperationError ValidateUtf8(in NativeJsonSchema schema, string json)
		{
			using var context = new JsonValidationContext(8, Allocator.Persistent);
			var mutableContext = context;

			JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(json), schema.AsView(), JsonValidationOptions.None,
				ref mutableContext, out var result);

			return result.ErrorCode;
		}

		private static JsonOperationError ValidateUtf16(in NativeJsonSchema schema, string json)
		{
			using var context = new JsonValidationContext(8, Allocator.Persistent);
			var mutableContext = context;

			JsonValidator.ValidateSchemaUtf16(json, schema.AsView(), JsonValidationOptions.None, ref mutableContext,
				out var result);

			return result.ErrorCode;
		}
	}
}
