using System.IO;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using UnityEditor;

namespace Saesentsessis.Tests.Editor.Json.Schema.Authoring
{
	// References to imported .uvjsonschema files
	public partial class InspectorAuthoringTests
	{
		private const string Folder = "Assets/InspectorAuthoringTestsTemp";

		[OneTimeTearDown]
		public void DeleteFiles()
		{
			AssetDatabase.DeleteAsset(Folder);
		}

		// The same as the text inside an array
		[TestCase("#bool")]
		[TestCase("#number(min: -5, max: 10)")]
		[TestCase("[ #string(min: 2, max: 8) ]")]
		[TestCase("{ \"id\": #number, #optional \"name\": #string, #optional \"tags\": [ #string ] }")]
		[TestCase("{ #optional \"only\": #bool }")]
		[TestCase("#flexible { \"a\": { \"b\": { #optional \"c\": #decimal } } }")]
		[TestCase("#unique [ #string ]")]
		[TestCase("#unique(n) [ { \"id\": #number, \"n\": #number, #optional \"x\": #bool } ]")]
		[TestCase("{ \"a b\": #bool, \"q\\\"q\": #number, \"\\u043a\": #string, \"\": #any }")]
		[TestCase("#nullable #string(max: 4)")]
		[TestCase("#nullable #unique(n) [ #nullable { \"id\": #number, \"n\": #nullable #number } ]")]
		[TestCase("{ \"a\": #nullable [ #nullable #bool ], \"b\": [ #any ], \"c\": #nullable #flexible { \"d\": #bool } }")]
		public void ReferencedFile_IsCopiedWhole(string text)
		{
			var file = Import("Whole", text);
			var asset = CreateArrayOf(file);

			using var expected = TestUtils.CompileSchema("[ " + text + " ]");

			Assert.AreEqual(JsonUtils.SchemaToString(in expected, null, null),
				JsonUtils.SchemaToString(in asset.RuntimeSchema, null, null));
			Assert.AreEqual(expected.Nodes.Length, asset.RuntimeSchema.Nodes.Length);
			Assert.AreEqual(expected.Properties.Length, asset.RuntimeSchema.Properties.Length);
		}

		[TestCase("[{\"id\":1}]", JsonOperationError.None)]
		[TestCase("[{\"id\":1,\"name\":\"abc\"}]", JsonOperationError.None)]
		[TestCase("[{\"id\":1,\"name\":2}]", JsonOperationError.ValueIsNotAString)]
		[TestCase("[{\"name\":\"abc\"}]", JsonOperationError.MissingRequiredFields)]
		[TestCase("[{\"id\":1,\"other\":2}]", JsonOperationError.UndeclaredObjectKey)]
		public void ReferencedFile_Validates(string json, JsonOperationError expected)
		{
			var asset = CreateArrayOf(Import("Record", "{ \"id\": #number, #optional \"name\": #string }"));

			AssertVerdict(asset, json, expected);
		}

		[TestCase("[{\"id\":1,\"children\":[{\"id\":1,\"children\":[]},{\"id\":2}]}]", JsonOperationError.None)]
		[TestCase("[{\"id\":1,\"children\":[{\"id\":2,\"children\":[{\"id\":true}]}]}]", JsonOperationError.ValueIsNotANumber)]
		[TestCase("[{\"id\":1,\"children\":[{\"id\":2,\"children\":[{}]}]}]", JsonOperationError.MissingRequiredFields)]
		// The key that #unique compares, below the first level too
		[TestCase("[{\"id\":1,\"children\":[{\"id\":2,\"x\":1},{\"id\":2,\"x\":2}]}]", JsonOperationError.DuplicateArrayElement)]
		[TestCase("[{\"id\":1,\"children\":[{\"id\":3,\"children\":[{\"id\":2,\"x\":1},{\"id\":2,\"x\":2}]}]}]", JsonOperationError.DuplicateArrayElement)]
		[TestCase("[{\"id\":1,\"children\":[{\"x\":1,\"id\":2},{\"x\":1,\"id\":3}]}]", JsonOperationError.None)]
		public void RecursiveFile_Validates(string json, JsonOperationError expected)
		{
			var asset = CreateArrayOf(Import("Tree",
				"#anchor(Node) { #optional \"x\": #number, \"id\": #number, #optional \"children\": #unique(id) [ #ref(Node) ] }"));

			AssertVerdict(asset, json, expected);
		}

		[Test]
		public void RecursiveArrayFile_Validates()
		{
			var asset = CreateArrayOf(Import("Nested", "#anchor(List) [ #ref(List) ]"));

			AssertVerdict(asset, "[[[],[[]]],[]]", JsonOperationError.None);
			AssertVerdict(asset, "[[[],[1]],[]]", JsonOperationError.ValueIsNotAnArray);
		}

		// Two objects that refer to each other, next to an asset with the same keys and the same file again
		[Test]
		public void FilesAndAssets_CanBeMixed()
		{
			var file = Import("Mutual",
				"{ \"a\": #anchor(A) { \"id\": #number, #optional \"b\": #anchor(B) { \"id\": #string, #optional \"a\": #ref(A) } }, \"b\": #ref(B) }");
			var record = CreateRecordAsset(false);
			var asset = CreateAsset(root =>
			{
				SetNode(root, new JsonObjectSchema());
				AddProperty(root, "required", "first", value => SetReference(value, file));
				AddProperty(root, "required", "id", value => SetReference(value, record));
				AddProperty(root, "optional", "second", value => SetReference(value, file));
			});

			const string pair = "{\"a\":{\"id\":1,\"b\":{\"id\":\"x\",\"a\":{\"id\":2}}},\"b\":{\"id\":\"y\"}}";
			const string wrong = "{\"a\":{\"id\":1,\"b\":{\"id\":\"x\",\"a\":{\"id\":\"z\"}}},\"b\":{\"id\":\"y\"}}";
			const string record1 = "{\"id\":1,\"name\":\"n\"}";

			AssertVerdict(asset, $"{{\"first\":{pair},\"id\":{record1}}}", JsonOperationError.None);
			AssertVerdict(asset, $"{{\"first\":{pair},\"id\":{record1},\"second\":{pair}}}", JsonOperationError.None);
			AssertVerdict(asset, $"{{\"first\":{pair},\"id\":{record1},\"second\":{wrong}}}", JsonOperationError.ValueIsNotANumber);
			AssertVerdict(asset, $"{{\"first\":{pair},\"id\":{pair}}}", JsonOperationError.UndeclaredObjectKey);
		}

		private JsonSchemaDescriptorAsset CreateArrayOf(JsonSchemaDescriptor element)
		{
			return CreateAsset(root =>
			{
				SetNode(root, new JsonArraySchema());
				SetReference(root.FindPropertyRelative("element"), element);
			});
		}

		// Also long enough for the two-stage validator
		private static void AssertVerdict(JsonSchemaDescriptor asset, string json, JsonOperationError expected)
		{
			Assert.AreEqual(expected, Validate(asset, json), json);
			Assert.AreEqual(expected, Validate(asset, new string(' ', 200) + json), json);
		}

		private static JsonSchemaDescriptor Import(string name, string text)
		{
			Directory.CreateDirectory(Folder);

			var path = $"{Folder}/{name}.uvjsonschema";
			File.WriteAllText(path, text);
			AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

			var schema = AssetDatabase.LoadAssetAtPath<JsonSchemaDescriptor>(path);
			Assert.IsNotNull(schema, "The file wasn't imported.");

			return schema;
		}
	}
}
