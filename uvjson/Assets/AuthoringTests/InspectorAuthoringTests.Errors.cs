using System;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Results;

namespace Saesentsessis.Tests.Editor.Json.Schema.Authoring
{
	// Schemas that can't be compiled
	public partial class InspectorAuthoringTests
	{
		[TestCase("required", "id", "required", "id")]
		[TestCase("required", "id", "optional", "id")]
		[TestCase("optional", "id", "optional", "id")]
		[TestCase("required", "", "optional", "")]
		public void DuplicateKey_IsAnError(string firstList, string firstKey, string secondList, string secondKey)
		{
			var asset = CreateAsset(root =>
			{
				SetNode(root, new JsonObjectSchema());
				AddProperty(root, firstList, firstKey, value => SetNode(value, new JsonBooleanSchema()));
				AddProperty(root, secondList, secondKey, value => SetNode(value, new JsonStringSchema()));
			});

			AssertError(asset, $"Key \"{firstKey}\" is declared twice in the root object.");
		}

		[Test]
		public void DuplicateKey_IsFoundInNestedObjects()
		{
			var asset = CreateAsset(root =>
			{
				SetNode(root, new JsonObjectSchema());
				AddProperty(root, "required", "id", value => SetNode(value, new JsonBooleanSchema()));
				AddProperty(root, "optional", "items", value =>
				{
					SetNode(value, new JsonArraySchema());
					AuthorTwice(value.FindPropertyRelative("element"), "price");
				});
			});

			AssertError(asset, "Key \"price\" is declared twice in the object at items[].");
		}

		[Test]
		public void DuplicateKey_IsFoundInReferencedAssets()
		{
			var item = CreateAsset(root => AuthorTwice(root, "price"));
			item.name = "Item";

			var asset = CreateAsset(root =>
			{
				SetNode(root, new JsonArraySchema());
				SetReference(root.FindPropertyRelative("element"), item);
			});

			AssertError(asset, "Key \"price\" is declared twice in the root object of \"Item\".");
		}

		// Keys that only look alike, and the same key in different objects
		[Test]
		public void DifferentKeys_AreNoError()
		{
			var asset = CreateAsset(root =>
			{
				SetNode(root, new JsonObjectSchema());
				AddProperty(root, "required", "id", value => SetNode(value, new JsonBooleanSchema()));
				AddProperty(root, "required", "Id", value => SetNode(value, new JsonBooleanSchema()));
				AddProperty(root, "required", "id ", value => SetNode(value, new JsonBooleanSchema()));
				AddProperty(root, "optional", "child", value =>
				{
					SetNode(value, new JsonObjectSchema());
					AddProperty(value, "required", "id", inner => SetNode(inner, new JsonBooleanSchema()));
				});
			});

			Assert.IsFalse(asset.TryGetError(out var error), error);
			Assert.AreEqual(JsonOperationError.None, Validate(asset, "{\"id\":true,\"Id\":true,\"id \":true,\"child\":{\"id\":true}}"));
		}

		[Test]
		public void FixedSchema_Compiles()
		{
			var asset = CreateAsset(root => AuthorTwice(root, "price"));
			AssertError(asset, "Key \"price\" is declared twice in the root object.");

			Edit(asset, root => root.FindPropertyRelative("required").GetArrayElementAtIndex(1)
				.FindPropertyRelative("key").stringValue = "cost");

			Assert.IsFalse(asset.TryGetError(out var error), error);
			Assert.AreEqual(JsonOperationError.None, Validate(asset, "{\"price\":true,\"cost\":true}"));
		}

		[Test]
		public void ReferencesToEachOther_AreAnError()
		{
			var first = CreateAsset(_ => { });
			var second = CreateAsset(root => SetReference(root, first));
			first.name = "First";
			Edit(first, root => SetReference(root, second));

			var asset = CreateAsset(root =>
			{
				SetNode(root, new JsonArraySchema());
				SetReference(root.FindPropertyRelative("element"), first);
			});

			AssertError(asset, "\"First\" only refers back to itself.");
		}

		[Test]
		public void ReferenceAsRoot_IsAnError()
		{
			var record = CreateRecordAsset(false);
			var asset = CreateAsset(root => SetReference(root, record));

			AssertError(asset, "The root can't be a reference to another schema.");
		}

		private static void AuthorTwice(UnityEditor.SerializedProperty node, string key)
		{
			SetNode(node, new JsonObjectSchema());
			AddProperty(node, "required", key, value => SetNode(value, new JsonBooleanSchema()));
			AddProperty(node, "required", key, value => SetNode(value, new JsonBooleanSchema()));
		}

		private static void AssertError(JsonSchemaDescriptorAsset asset, string expected)
		{
			Assert.IsTrue(asset.TryGetError(out var error));
			Assert.AreEqual(expected, error);

			var exception = Assert.Throws<ArgumentException>(() => _ = asset.RuntimeSchema.Nodes.Length);
			StringAssert.Contains(expected, exception.Message);
			Assert.IsFalse(asset.IsRuntimeSchemaCreated);
		}
	}
}
