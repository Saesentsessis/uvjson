using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Utils;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Tests.Editor.Json.Schema.Authoring
{
	/// <summary>
	/// The "Inspector Authoring" sample: schemas built through the Inspector's serialized properties compile to the
	/// same runtime schema as the equivalent <c>.uvjsonschema</c> text.
	/// </summary>
	public class InspectorAuthoringTests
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
				AddProperty(root, "optional", "nothing", _ => { });
			});

			const string text = "{ \"count\": #number(min: 0, max: 100), \"ratio\": #decimal(min: -1.5, max: 2.5), " +
			                    "\"enabled\": #bool, \"tags\": [ #string ], #optional \"nothing\": #null }";

			using var expected = TestUtils.CompileSchema(text);

			Assert.AreEqual(JsonUtils.SchemaToString(in expected, null, null),
				JsonUtils.SchemaToString(in asset.RuntimeSchema, null, null));
			Assert.IsTrue(asset.IsRuntimeSchemaCreated);
		}

		[TestCase("{\"id\":1,\"name\":\"a\"}", JsonOperationError.None)]
		[TestCase("{\"name\":\"a\",\"id\":1}", JsonOperationError.None)]
		[TestCase("{\"id\":1}", JsonOperationError.None)]
		[TestCase("{\"name\":\"a\"}", JsonOperationError.MissingRequiredFields)]
		[TestCase("{\"id\":1,\"other\":2}", JsonOperationError.InvalidObjectSchema)]
		public void Object_ValidatesDocuments(string json, JsonOperationError expected)
		{
			var asset = CreateRecordAsset(false);

			Assert.AreEqual(expected, Validate(asset, json));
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
				nameof(JsonArraySchema), nameof(JsonBooleanSchema), nameof(JsonNumberSchema), nameof(JsonObjectSchema),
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

		private static void SetReference(SerializedProperty property, JsonSchemaDescriptorAsset target)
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
			var context = JsonValidationContext.ForSchema(view, JsonValidationContext.DefaultMaxDepth, Allocator.Temp);

			JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(json), view, JsonValidationOptions.None, ref context,
				out var result);

			return result.ErrorCode;
		}
	}
}
