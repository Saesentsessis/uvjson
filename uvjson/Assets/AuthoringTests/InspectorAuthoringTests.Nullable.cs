using System;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using UnityEditor;

namespace Saesentsessis.Tests.Editor.Json.Schema.Authoring
{
	// Nullable values, values of any type, and values without a type
	public partial class InspectorAuthoringTests
	{
		private static readonly Action<SerializedProperty> Any = value => SetNode(value, new JsonAnySchema());

		[TestCase("#number")]
		[TestCase("#string")]
		[TestCase("#bool")]
		[TestCase("[ #bool ]")]
		[TestCase("{ \"id\": #number, #optional \"name\": #string }")]
		public void EveryType_CanBeNullable(string type)
		{
			Action<SerializedProperty> author = type[0] switch
			{
				'[' => value =>
				{
					SetNode(value, new JsonArraySchema());
					Bool(value.FindPropertyRelative("element"));
				},
				'{' => value =>
				{
					SetNode(value, new JsonObjectSchema());
					AddProperty(value, "required", "id", Number);
					AddProperty(value, "optional", "name", Text);
				},
				_ => type switch { "#number" => Number, "#string" => Text, _ => Bool }
			};

			author += SetNullable;

			// As the root, an element, and through a reference
			var asset = CreateAsset(author);
			AssertCompilesTo(asset, "#nullable " + type);
			AssertCompilesTo(CreateArrayOf(asset), $"[ #nullable {type} ]");
			AssertVerdict(asset, "null", JsonOperationError.None);
		}

		// Only the reference is nullable, not what it refers to
		[Test]
		public void NullableReference_LeavesTheOtherAssetAlone([Values(false, true)] bool isFile, [Values(false, true)] bool isNullableFirst)
		{
			JsonSchemaDescriptor target = isFile
				? Import("NullableTarget", "#unique(id) [ { \"x\": #bool, \"id\": #number } ]")
				: CreateAsset(root => SetUnique(root, "id", value =>
				{
					SetNode(value, new JsonObjectSchema());
					AddProperty(value, "required", "x", Bool);
					AddProperty(value, "required", "id", Number);
				}));

			var asset = CreateAsset(root =>
			{
				SetNode(root, new JsonObjectSchema());

				foreach (var key in isNullableFirst ? new[] { "a", "b" } : new[] { "b", "a" })
				{
					AddProperty(root, "required", key, value =>
					{
						SetReference(value, target);

						if (key == "a")
							SetNullable(value);
					});
				}
			});

			const string twice = "[{\"x\":true,\"id\":1},{\"x\":true,\"id\":1}]";
			AssertVerdict(asset, "{\"a\":null,\"b\":[]}", JsonOperationError.None);
			AssertVerdict(asset, "{\"a\":[],\"b\":null}", JsonOperationError.ValueIsNotAnArray);
			AssertVerdict(asset, $"{{\"a\":{twice},\"b\":[]}}", JsonOperationError.DuplicateArrayElement);
			AssertVerdict(asset, $"{{\"a\":[],\"b\":{twice}}}", JsonOperationError.DuplicateArrayElement);
		}

		// The nullable copy of the root is made last, but the root stays the last node
		[Test]
		public void NullableReferenceToItself_EndsWithNull()
		{
			var asset = CreateAsset(root =>
			{
				SetNode(root, new JsonObjectSchema());
				AddProperty(root, "required", "next", value =>
				{
					SetReference(value, (JsonSchemaDescriptorAsset)root.serializedObject.targetObject);
					SetNullable(value);
				});
			});

			AssertVerdict(asset, "{\"next\":{\"next\":null}}", JsonOperationError.None);
			AssertVerdict(asset, "{\"next\":{\"next\":1}}", JsonOperationError.ValueIsNotAnObject);
			AssertVerdict(asset, "null", JsonOperationError.ValueIsNotAnObject);
			StringAssert.Contains("#nullable", JsonUtils.SchemaToString(in asset.RuntimeSchema, null, null));
		}

		[Test]
		public void AnyValue_IsAccepted()
		{
			var asset = CreateAsset(root =>
			{
				SetNode(root, new JsonArraySchema());
				Any(root.FindPropertyRelative("element"));
			});

			AssertCompilesTo(asset, "[ #any ]");
			AssertVerdict(asset, "[1,\"a\",null,{\"b\":[true]}]", JsonOperationError.None);
			AssertVerdict(asset, "{}", JsonOperationError.ValueIsNotAnArray);
			AssertError(CreateAsset(root => SetUnique(root, string.Empty, Any)),
				"Root: values of any type can't be compared, so \"Unique Elements\" doesn't work for them.");
		}

		[Test]
		public void ValuesWithoutAType_AreAnError()
		{
			AssertError(CreateAsset(_ => { }), "Root: no type is chosen.");
			AssertError(CreateAsset(root => SetNode(root, new JsonArraySchema())), "[]: no type is chosen.");

			AssertError(CreateAsset(root =>
			{
				SetNode(root, new JsonObjectSchema());
				AddProperty(root, "required", "a", Bool);
				AddProperty(root, "optional", "b", _ => { });
			}), "b: no type is chosen.");

			AssertError(CreateAsset(root =>
			{
				SetNode(root, new JsonObjectSchema());
				AddProperty(root, "required", "a", value => SetReference(value, null));
			}), "a: the reference is empty.");
		}

		private static void SetNullable(SerializedProperty node)
		{
			node.FindPropertyRelative("nullable").boolValue = true;
		}
	}
}
