using System;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using UnityEditor;

namespace Saesentsessis.Tests.Editor.Json.Schema.Authoring
{
	// Arrays without equal elements: #unique in a .uvjsonschema
	public partial class InspectorAuthoringTests
	{
		private static readonly Action<SerializedProperty> Number = value => SetNumber(value, Whole, 0, 0);
		private static readonly Action<SerializedProperty> Text = value => SetNode(value, new JsonStringSchema());
		private static readonly Action<SerializedProperty> Bool = value => SetNode(value, new JsonBooleanSchema());

		[TestCase("#number", "[1,2,3]", "[1,2,1]")]
		[TestCase("#string", "[\"a\",\"b\"]", "[\"a\",\"b\",\"\\u0061\"]")]
		[TestCase("#bool", "[true,false]", "[true,false,true]")]
		[TestCase("#nullable #number", "[1,null,2]", "[null,1,null]")]
		public void UniqueValues(string type, string valid, string invalid)
		{
			var asset = CreateAsset(root => SetUnique(root, string.Empty, type switch
			{
				"#number" => Number,
				"#string" => Text,
				"#bool" => Bool,
				_ => value =>
				{
					Number(value);
					SetNullable(value);
				}
			}));

			AssertCompilesTo(asset, $"#unique [ {type} ]");
			AssertVerdict(asset, valid, JsonOperationError.None);
			AssertVerdict(asset, invalid, JsonOperationError.DuplicateArrayElement);
		}

		// The key's place among the properties, its kind and its spelling
		[TestCase("id", "#unique(id) [ { \"id\": #number, \"item id\": #string, #optional \"\": #string, #optional \"n\": #number } ]")]
		[TestCase("item id", "#unique(\"item id\") [ { \"id\": #number, \"item id\": #string, #optional \"\": #string, #optional \"n\": #number } ]")]
		[TestCase("n", "#unique(n) [ { \"id\": #number, \"item id\": #string, #optional \"\": #string, #optional \"n\": #number } ]")]
		[TestCase("", "#unique(\"\") [ { \"id\": #number, \"item id\": #string, #optional \"\": #string, #optional \"n\": #number } ]")]
		public void UniqueKey_IsFound(string key, string text)
		{
			var asset = CreateAsset(root => SetUnique(root, key, AuthorItem));

			AssertCompilesTo(asset, text);

			// The first two differ in everything, the third only shares the key with the first
			var third = "{\"id\":3,\"item id\":\"c\",\"\":\"z\",\"n\":30}";
			var pair = "{\"id\":1,\"item id\":\"a\",\"\":\"x\",\"n\":10},{\"id\":2,\"item id\":\"b\",\"\":\"y\",\"n\":20}";
			var shared = key switch
			{
				"id" => third.Replace(":3,", ":1,"),
				"item id" => third.Replace("\"c\"", "\"a\""),
				"n" => third.Replace(":30", ":10"),
				_ => third.Replace("\"z\"", "\"x\"")
			};

			AssertVerdict(asset, $"[{pair},{third}]", JsonOperationError.None);
			AssertVerdict(asset, $"[{pair},{shared}]", JsonOperationError.DuplicateArrayElement);
		}

		[Test]
		public void UniqueKey_IsFoundThroughReferences()
		{
			var item = CreateAsset(AuthorItem);
			var link = CreateAsset(root => SetReference(root, item));
			var file = Import("UniqueItem", "{ #optional \"n\": #number, \"id\": #number, \"item id\": #string }");
			var fileLink = CreateAsset(root => SetReference(root, file));

			foreach (var target in new[] { item, link, file, fileLink })
			{
				var asset = CreateAsset(root => SetUnique(root, "id", value => SetReference(value, target)));

				Assert.IsFalse(asset.TryGetError(out var error), error);
				AssertVerdict(asset, "[{\"id\":1,\"item id\":\"a\"},{\"id\":2,\"item id\":\"a\"}]", JsonOperationError.None);
				AssertVerdict(asset, "[{\"id\":1,\"item id\":\"a\"},{\"id\":1,\"item id\":\"b\"}]", JsonOperationError.DuplicateArrayElement);
			}
		}

		// The value of the key is in another asset or file
		[Test]
		public void UniqueKey_CanBeAReference()
		{
			var number = CreateAsset(Number.Invoke);

			foreach (var target in new[] { number, Import("UniqueId", "#number") })
			{
				var asset = CreateAsset(root => SetUnique(root, "id", element =>
				{
					SetNode(element, new JsonObjectSchema());
					AddProperty(element, "required", "id", value => SetReference(value, target));
				}));

				Assert.IsFalse(asset.TryGetError(out var error), error);
				AssertVerdict(asset, "[{\"id\":1},{\"id\":2}]", JsonOperationError.None);
				AssertVerdict(asset, "[{\"id\":1},{\"id\":1}]", JsonOperationError.DuplicateArrayElement);
			}
		}

		// The element is the schema that the array is in
		[Test]
		public void UniqueKey_WorksInRecursiveSchemas()
		{
			var asset = CreateAsset(root =>
			{
				SetNode(root, new JsonObjectSchema());
				AddProperty(root, "optional", "x", Number);
				AddProperty(root, "required", "id", Number);
			});
			Edit(asset, root => AddProperty(root, "optional", "children",
				value => SetUnique(value, "id", element => SetReference(element, asset))));

			AssertVerdict(asset, "{\"id\":1,\"children\":[{\"id\":1,\"x\":1},{\"id\":2,\"x\":1,\"children\":[{\"id\":1}]}]}", JsonOperationError.None);
			AssertVerdict(asset, "{\"id\":1,\"children\":[{\"id\":2,\"children\":[{\"id\":3},{\"id\":3}]}]}", JsonOperationError.DuplicateArrayElement);
		}

		// The same element with and without a key, and compared by two different ones
		[Test]
		public void UniqueArrays_AreKeptApart()
		{
			var item = CreateAsset(AuthorItem);
			var asset = CreateAsset(root =>
			{
				SetNode(root, new JsonObjectSchema());
				AddProperty(root, "optional", "any", value =>
				{
					SetNode(value, new JsonArraySchema());
					SetReference(value.FindPropertyRelative("element"), item);
				});
				AddProperty(root, "optional", "byId", value => SetUnique(value, "id", element => SetReference(element, item)));
				AddProperty(root, "optional", "byN", value => SetUnique(value, "n", element => SetReference(element, item)));
			});

			const string sameId = "[{\"id\":1,\"item id\":\"a\",\"n\":1},{\"id\":1,\"item id\":\"a\",\"n\":2}]";
			const string sameN = "[{\"id\":1,\"item id\":\"a\",\"n\":1},{\"id\":2,\"item id\":\"a\",\"n\":1}]";

			AssertVerdict(asset, $"{{\"any\":{sameId},\"byId\":{sameN},\"byN\":{sameId}}}", JsonOperationError.None);
			AssertVerdict(asset, $"{{\"byId\":{sameId}}}", JsonOperationError.DuplicateArrayElement);
			AssertVerdict(asset, $"{{\"byN\":{sameN}}}", JsonOperationError.DuplicateArrayElement);
		}

		[TestCase("array", "", "Root: arrays can't be compared, so \"Unique Elements\" doesn't work for them.")]
		[TestCase("array", "id", "Root: arrays can't be compared, so \"Unique Elements\" doesn't work for them.")]
		[TestCase("number", "id", "Root: \"Unique Key\" is only for arrays of objects.")]
		[TestCase("object", "", "Root: objects are compared by one of their keys: set \"Unique Key\".")]
		[TestCase("object", "ID", "Root: the elements have no key \"ID\" to compare.")]
		[TestCase("object", "flag", "Root: the unique key \"flag\" has to be a number or a string.")]
		public void UniqueErrors(string kind, string key, string expected)
		{
			Action<SerializedProperty> author = kind switch
			{
				"array" => value =>
				{
					SetNode(value, new JsonArraySchema());
					Bool(value.FindPropertyRelative("element"));
				},
				"number" => Number,
				_ => value =>
				{
					SetNode(value, new JsonObjectSchema());
					AddProperty(value, "required", "id", Number);
					AddProperty(value, "required", "flag", Bool);
				}
			};

			AssertError(CreateAsset(root => SetUnique(root, key, author)), expected);

			// The same through an asset and a file
			var text = kind switch { "array" => "[ #bool ]", "number" => "#number", _ => "{ \"id\": #number, \"flag\": #bool }" };

			foreach (var target in new[] { CreateAsset(author), Import("UniqueErrors", text) })
				AssertError(CreateAsset(root => SetUnique(root, key, value => SetReference(value, target))), expected);
		}

		[Test]
		public void UniqueErrors_SayWhere()
		{
			var item = CreateAsset(root =>
			{
				SetNode(root, new JsonObjectSchema());
				AddProperty(root, "required", "tags", value => SetUnique(value, "id", Text));
			});
			item.name = "Item";

			AssertError(item, "tags: \"Unique Key\" is only for arrays of objects.");
			AssertError(CreateArrayOf(item), "\"Item\", tags: \"Unique Key\" is only for arrays of objects.");
		}

		// The key is ignored while the box isn't ticked
		[Test]
		public void KeyWithoutUnique_IsIgnored()
		{
			var asset = CreateAsset(root =>
			{
				SetUnique(root, "missing", AuthorItem);
				root.FindPropertyRelative("uniqueElements").boolValue = false;
			});

			AssertRootError(asset, null);
			AssertVerdict(asset, "[{\"id\":1,\"item id\":\"a\"},{\"id\":1,\"item id\":\"a\"}]", JsonOperationError.None);
		}

		// The key's value is a reference loop that the search reaches through the array first
		[Test]
		public void UniqueKeyInAReferenceLoop_IsAnError()
		{
			var first = CreateAsset(_ => { });
			var second = CreateAsset(root => SetReference(root, first));
			Edit(first, root => SetReference(root, second));

			var asset = CreateAsset(root => SetNode(root, new JsonObjectSchema()));
			Edit(asset, root =>
			{
				AddProperty(root, "required", "list", value => SetUnique(value, "id", element => SetReference(element, asset)));
				AddProperty(root, "required", "id", value => SetReference(value, first));
			});

			Assert.IsTrue(asset.TryGetError(out _));
		}

		private static void AuthorItem(SerializedProperty node)
		{
			SetNode(node, new JsonObjectSchema());
			AddProperty(node, "required", "id", Number);
			AddProperty(node, "required", "item id", Text);
			AddProperty(node, "optional", "", Text);
			AddProperty(node, "optional", "n", Number);
		}

		private static void SetUnique(SerializedProperty property, string key, Action<SerializedProperty> element)
		{
			SetNode(property, new JsonArraySchema());
			property.FindPropertyRelative("uniqueElements").boolValue = true;
			property.FindPropertyRelative("uniqueKey").stringValue = key;
			element(property.FindPropertyRelative("element"));
		}

		private static void AssertCompilesTo(JsonSchemaDescriptorAsset asset, string text)
		{
			Assert.IsFalse(asset.TryGetError(out var error), error);

			using var expected = TestUtils.CompileSchema(text);

			Assert.AreEqual(JsonUtils.SchemaToString(in expected, null, null),
				JsonUtils.SchemaToString(in asset.RuntimeSchema, null, null));
			Assert.AreEqual(expected.Nodes.Length, asset.RuntimeSchema.Nodes.Length);
			Assert.AreEqual(expected.Keys.Length, asset.RuntimeSchema.Keys.Length);
		}
	}
}
