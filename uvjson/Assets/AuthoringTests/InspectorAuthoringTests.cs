using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Tests.Editor.Json.Schema.Authoring
{
	/// <summary>
	/// The "Inspector Authoring" sample: schemas built through the Inspector's serialized properties compile to the
	/// same runtime schema as the equivalent <c>.uvjsonschema</c> text.
	/// </summary>
#if UNITY_6000_6 && UNITY_EDITOR_LINUX
	// Signal 11 in TypeTreeQueries::HasManagedReferences, called by SerializedProperty.stringValue, in most runs on GitHub. It takes all other
	// tests down with it. Other versions pass there; 6000.7 passes on Windows. Try again without this on a newer 6000.6
	[Ignore("The 6000.6 Editor crashes on Linux when a string next to a [SerializeReference] field is set.")]
#endif
	public partial class InspectorAuthoringTests
	{
		private readonly List<JsonSchemaDescriptorAsset> _assets = new();

		[TearDown]
		public void DestroyAssets()
		{
			foreach (var asset in _assets)
				UnityEngine.Object.DestroyImmediate(asset);

			_assets.Clear();
		}

		[Test]
		public void EveryNodeType_CompilesLikeSchemaText()
		{
			var asset = CreateAsset(root =>
			{
				SetNode(root, new JsonObjectSchema());

				AddProperty(root, "required", "count", value => SetNumber(value, JsonNumberOptions.WholeNumber |
					JsonNumberOptions.MinBound | JsonNumberOptions.MaxBound, 0, 100));
				AddProperty(root, "required", "ratio", value => SetNumber(value, JsonNumberOptions.MinBound |
					JsonNumberOptions.MaxBound, BitConverter.DoubleToInt64Bits(-1.5), BitConverter.DoubleToInt64Bits(2.5)));
				AddProperty(root, "required", "enabled", value => SetNode(value, new JsonBooleanSchema()));
				AddProperty(root, "required", "tags", value =>
				{
					SetNode(value, new JsonArraySchema());
					SetNode(value.FindPropertyRelative("element"), new JsonStringSchema());
				});
				AddProperty(root, "optional", "anything", value => SetNode(value, new JsonAnySchema()));
			});

			const string text = "{ \"count\": #number(min: 0, max: 100), \"ratio\": #decimal(min: -1.5, max: 2.5), " +
			                    "\"enabled\": #bool, \"tags\": [ #string ], #optional \"anything\": #any }";

			using var expected = TestUtils.CompileSchema(text);

			Assert.AreEqual(JsonUtils.SchemaToString(in expected, null, null),
				JsonUtils.SchemaToString(in asset.RuntimeSchema, null, null));
			Assert.IsTrue(asset.IsRuntimeSchemaCreated);
		}

		[TestCase("{\"id\":1,\"name\":\"a\"}", JsonOperationError.None)]
		[TestCase("{\"name\":\"a\",\"id\":1}", JsonOperationError.None)]
		[TestCase("{\"id\":1}", JsonOperationError.None)]
		[TestCase("{\"name\":\"a\"}", JsonOperationError.MissingRequiredFields)]
		[TestCase("{\"id\":1,\"other\":2}", JsonOperationError.UndeclaredObjectKey)]
		public void Object_ValidatesDocuments(string json, JsonOperationError expected)
		{
			var asset = CreateRecordAsset(false);

			Assert.AreEqual(expected, Validate(asset, json));
		}

		[TestCase("\"ab\"", JsonOperationError.StringLengthOutOfRange)]
		[TestCase("\"abc\"", JsonOperationError.None)]
		[TestCase("\"abcdef\"", JsonOperationError.StringLengthOutOfRange)]
		public void StringLimits_AreEnforced(string json, JsonOperationError expected)
		{
			var asset = CreateAsset(root =>
			{
				SetNode(root, new JsonStringSchema());
				root.FindPropertyRelative("options").intValue = (int)JsonStringOptions.InRange;
				root.FindPropertyRelative("min").uintValue = 3;
				root.FindPropertyRelative("max").uintValue = 5;
			});

			Assert.AreEqual(expected, Validate(asset, json));
		}

		// "qutebzyb" has the same 32-bit hash as "email"
		[Test]
		public void Keys_AreMatchedByText()
		{
			var asset = CreateAsset(root =>
			{
				SetNode(root, new JsonObjectSchema());
				AddProperty(root, "required", "email", value => SetNode(value, new JsonBooleanSchema()));
			});

			Assert.AreEqual(JsonOperationError.None, Validate(asset, "{\"email\":true}"));
			Assert.AreEqual(JsonOperationError.UndeclaredObjectKey, Validate(asset, "{\"qutebzyb\":true}"));
		}

		// The Inspector's text is the key itself, not its JSON spelling
		[TestCase("my key", "{'my key':VALUE}")]
		[TestCase("a'b", "{'a^'b':VALUE}")]
		[TestCase("a^b", "{'a^^b':VALUE}")]
		[TestCase("1st", "{'1st':VALUE}")]
		[TestCase("", "{'':VALUE}")]
		[TestCase("@43a@43b", "{'@43a@43b':VALUE}")]
		[TestCase("@43a@43b", "{'^u043a^u043b':VALUE}")]
		public void AnyKey_IsMatched(string key, string json)
		{
			static string Raw(string text) => text.Replace('\'', '"').Replace('^', '\\').Replace("@43a", "\u043a").Replace("@43b", "\u043b");

			var asset = CreateAsset(root =>
			{
				SetNode(root, new JsonObjectSchema());
				AddProperty(root, "optional", Raw(key), value => SetNode(value, new JsonBooleanSchema()));
			});

			// Also long enough for the two-stage validator
			foreach (var padding in new[] { "", new string(' ', 200) })
			{
				Assert.AreEqual(JsonOperationError.None, Validate(asset, Raw(json).Replace("VALUE", "true") + padding));
				Assert.AreEqual(JsonOperationError.ValueIsNotABoolean, Validate(asset, Raw(json).Replace("VALUE", "1") + padding));
			}
		}

		[Test]
		public void ScalarRoot_Validates()
		{
			var asset = CreateAsset(root => SetNode(root, new JsonBooleanSchema()));

			Assert.AreEqual(JsonOperationError.None, Validate(asset, "true"));
			Assert.AreEqual(JsonOperationError.ValueIsNotABoolean, Validate(asset, "1"));
		}

		[Test]
		public void AdditionalProperties_AreAcceptedWhenAllowed()
		{
			var asset = CreateRecordAsset(true);

			Assert.AreEqual(JsonOperationError.None, Validate(asset, "{\"id\":1,\"other\":2}"));
		}

		[Test]
		public void Reference_CompilesTheReferencedAsset()
		{
			var record = CreateRecordAsset(false);
			var list = CreateAsset(root =>
			{
				SetNode(root, new JsonArraySchema());
				SetReference(root.FindPropertyRelative("element"), record);
			});

			Assert.AreEqual(JsonOperationError.None, Validate(list, "[{\"id\":1},{\"id\":2,\"name\":\"b\"}]"));
			Assert.AreEqual(JsonOperationError.MissingRequiredFields, Validate(list, "[{\"id\":1},{\"name\":\"b\"}]"));
		}

		[Test]
		public void SelfReference_ValidatesNestedDocuments()
		{
			JsonSchemaDescriptorAsset asset = null;
			asset = CreateAsset(root =>
			{
				SetNode(root, new JsonObjectSchema());
				AddProperty(root, "required", "id", value => SetNumber(value, JsonNumberOptions.WholeNumber, 0, 0));
				AddProperty(root, "optional", "child",
					value => SetReference(value, (JsonSchemaDescriptorAsset)root.serializedObject.targetObject));
			});

			Assert.AreEqual(JsonOperationError.None, Validate(asset, "{\"id\":1,\"child\":{\"id\":2,\"child\":{\"id\":3}}}"));
			Assert.AreEqual(JsonOperationError.MissingRequiredFields,
				Validate(asset, "{\"id\":1,\"child\":{\"id\":2,\"child\":{}}}"));
		}

		[Test]
		public void ReferenceAsRoot_Throws()
		{
			var record = CreateRecordAsset(false);
			var asset = CreateAsset(root => SetReference(root, record));

			Assert.Throws<ArgumentException>(() => _ = asset.RuntimeSchema.Nodes.Length);
		}

		[Test]
		public void Names_AreCollectedForDiagnostics()
		{
			var asset = CreateRecordAsset(false);

			Assert.IsTrue(asset.RuntimeSchema.IsCreated);
			CollectionAssert.AreEquivalent(new[] { "id", "name" }, asset.PropertyNameMap.Values);
			CollectionAssert.AreEqual(new[] { asset.DisplayName }, asset.NodeNameMap.Values);
			StringAssert.Contains("name", JsonUtils.SchemaToString(in asset.RuntimeSchema, asset.NodeNameMap,
				asset.PropertyNameMap));
		}

		[Test]
		public void ResetSchema_PicksUpChanges()
		{
			var asset = CreateRecordAsset(false);
			Assert.AreEqual(JsonOperationError.None, Validate(asset, "{\"id\":1}"));

			Edit(asset, root => AddProperty(root, "required", "extra", value => SetNode(value, new JsonBooleanSchema())));
			asset.ResetSchema();

			Assert.AreEqual(JsonOperationError.MissingRequiredFields, Validate(asset, "{\"id\":1}"));
		}

		[Test]
		public void Asset_HasItsOwnEditor()
		{
			var asset = CreateRecordAsset(false);
			var editor = UnityEditor.Editor.CreateEditor(asset);

			try
			{
				Assert.AreEqual("JsonSchemaDescriptorAssetEditor", editor.GetType().Name);
			}
			finally
			{
				UnityEngine.Object.DestroyImmediate(editor);
			}
		}

		[Test]
		public void AuthoringTypes_AreOfferedByTheSelector()
		{
			var names = TypeCache.GetTypesDerivedFrom<IJsonSchemaNode>().Select(type => type.Name);

			CollectionAssert.AreEquivalent(new[]
			{
				nameof(JsonAnySchema), nameof(JsonArraySchema), nameof(JsonBooleanSchema), nameof(JsonNumberSchema), nameof(JsonObjectSchema),
				nameof(JsonReferenceSchema), nameof(JsonStringSchema)
			}, names);
		}

		private JsonSchemaDescriptorAsset CreateRecordAsset(bool allowAdditional)
		{
			return CreateAsset(root =>
			{
				SetNode(root, new JsonObjectSchema());
				root.FindPropertyRelative("allowAdditionalProperties").boolValue = allowAdditional;
				AddProperty(root, "required", "id", value => SetNumber(value, JsonNumberOptions.WholeNumber, 0, 0));
				AddProperty(root, "optional", "name", value => SetNode(value, new JsonStringSchema()));
			});
		}

		private JsonSchemaDescriptorAsset CreateAsset(Action<SerializedProperty> author)
		{
			var asset = ScriptableObject.CreateInstance<JsonSchemaDescriptorAsset>();
			_assets.Add(asset);
			Edit(asset, author);

			return asset;
		}

		private static void Edit(JsonSchemaDescriptorAsset asset, Action<SerializedProperty> author)
		{
			using var serialized = new SerializedObject(asset);
			author(serialized.FindProperty("root"));
			serialized.ApplyModifiedPropertiesWithoutUndo();
		}

		private static void SetNode(SerializedProperty property, IJsonSchemaNode node)
		{
			property.managedReferenceValue = node;
			// The new object's fields are serialized properties only after this
			property.serializedObject.ApplyModifiedPropertiesWithoutUndo();
			property.serializedObject.Update();
		}

		private static void SetNumber(SerializedProperty property, JsonNumberOptions options, long min, long max)
		{
			SetNode(property, new JsonNumberSchema());
			property.FindPropertyRelative("options").intValue = (int)options;
			property.FindPropertyRelative("min").longValue = min;
			property.FindPropertyRelative("max").longValue = max;
		}

		private static void SetReference(SerializedProperty property, JsonSchemaDescriptor target)
		{
			SetNode(property, new JsonReferenceSchema());
			property.FindPropertyRelative("reference").objectReferenceValue = target;
		}

		private static void AddProperty(SerializedProperty objectNode, string list, string key,
			Action<SerializedProperty> author)
		{
			var array = objectNode.FindPropertyRelative(list);
			array.arraySize++;

			var element = array.GetArrayElementAtIndex(array.arraySize - 1);
			element.FindPropertyRelative("key").stringValue = key;

			// Growing an array copies its last element, the managed reference included
			var value = element.FindPropertyRelative("value");
			SetNode(value, null);
			author(value);
		}

		private static JsonOperationError Validate(JsonSchemaDescriptor asset, string json)
		{
			var view = asset.RuntimeSchema.AsView();
			var context = JsonValidationContext.ForSchema(view, JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);

			JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(json), view, JsonValidationOptions.None, ref context,
				out var result);
			context.Dispose();

			return result.ErrorCode;
		}
	}
}
