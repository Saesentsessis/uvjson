using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Results;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Tests.Editor.Json.Schema.Authoring
{
	// The Inspector itself, drawn in a window
	public partial class InspectorAuthoringTests
	{
		[Test]
		public void Preview_IsBuiltOncePerCompilation()
		{
			var asset = CreateRecordAsset(false);
			asset.ResetSchema();

			Draw(asset, window =>
			{
				Set(window, "_schemaExpanded", true);
				window.Redraw();

				var preview = Get<GUIContent>(window, "_preview");
				StringAssert.Contains("name", preview.text);

				for (var i = 0; i < 3; i++)
					window.Redraw();

				Assert.AreSame(preview, Get<GUIContent>(window, "_preview"));

				Edit(asset, root => AddProperty(root, "optional", "extra", Number));
				asset.ResetSchema();
				window.Redraw();

				StringAssert.Contains("extra", Get<GUIContent>(window, "_preview").text);
			});
		}

		// A change drops the compiled schema, and the Inspector has to offer to compile it again
		[Test]
		public void AutoRefresh_CompilesAfterAChange([Values(false, true)] bool isOn)
		{
			var asset = CreateRecordAsset(false);
			asset.ResetSchema();

			Draw(asset, window =>
			{
				Set(window, "_schemaExpanded", true);
				Set(window, "_autoRefresh", isOn);
				window.Redraw();
				Assert.IsTrue(Get<bool>(window, "_isPreviewShown"));

				Edit(asset, root => AddProperty(root, "optional", "extra", Bool));
				Assert.IsFalse(asset.IsRuntimeSchemaCreated);
				window.Redraw();

				Assert.AreEqual(isOn, asset.IsRuntimeSchemaCreated);
				Assert.AreEqual(isOn, Get<bool>(window, "_isPreviewShown"));
				Assert.AreEqual(isOn, Get<bool>(window, "_isSizeShown"));
			});
		}

		// Also with auto refresh, which must not compile a schema that has an error
		[Test]
		public void Error_ComesAndGoes([Values(false, true)] bool autoRefresh)
		{
			var item = CreateAsset(AuthorItem);
			var asset = CreateArrayOf(item);

			Draw(asset, window =>
			{
				Set(window, "_autoRefresh", autoRefresh);
				window.Redraw();
				Assert.IsNull(Get<string>(window, "_error"));

				// In the schema that this one refers to
				Edit(item, root => AddProperty(root, "optional", "id", Bool));
				window.Redraw();
				StringAssert.Contains("Key \"id\" is declared twice", Get<string>(window, "_error"));

				Edit(item, root => root.FindPropertyRelative("optional").arraySize--);
				window.Redraw();
				Assert.IsNull(Get<string>(window, "_error"));
			});
		}

		// Nothing is applied, and so nothing compiled, before Enter
		[Test]
		public void Limits_ApplyOnEnter()
		{
			var number = CreateAsset(root => SetNumber(root, Whole | JsonNumberOptions.InRange, 3, 9));
			var text = CreateAsset(root => SetString(root, JsonStringOptions.InRange, 3, 9));

			AssertAppliesOnEnter(number, 4, '7', () => ((JsonNumberSchema)number.Root).Min, 3L, 7L);
			AssertAppliesOnEnter(number, 5, '8', () => ((JsonNumberSchema)number.Root).Max, 9L, 8L);
			AssertAppliesOnEnter(text, 4, '5', () => ((JsonStringSchema)text.Root).MinLength, 3u, 5u);
			AssertAppliesOnEnter(text, 5, '6', () => ((JsonStringSchema)text.Root).MaxLength, 9u, 6u);

			// No number
			AssertAppliesOnEnter(number, 4, 'x', () => ((JsonNumberSchema)number.Root).Min, 7L, 7L);
			AssertAppliesOnEnter(text, 4, '-', () => ((JsonStringSchema)text.Root).MinLength, 5u, 5u);
		}

		[Test]
		public void UnsignedLimits_ApplyOnEnter()
		{
			var asset = CreateAsset(root => SetUnsigned(root, Whole | JsonNumberOptions.InRange, 3, ulong.MaxValue));

			AssertAppliesOnEnter(asset, 4, '7', () => unchecked((ulong)((JsonNumberSchema)asset.Root).Min), 3ul, 7ul);
			AssertAppliesOnEnter(asset, 5, '8', () => unchecked((ulong)((JsonNumberSchema)asset.Root).Max), ulong.MaxValue, 8ul);
			AssertAppliesOnEnter(asset, 5, '-', () => unchecked((ulong)((JsonNumberSchema)asset.Root).Max), 8ul, 8ul);
		}

		[Test]
		public void DecimalLimits_ApplyOnEnter()
		{
			var asset = CreateAsset(root => SetNumber(root, JsonNumberOptions.InRange, BitConverter.DoubleToInt64Bits(1.5),
				BitConverter.DoubleToInt64Bits(9.5)));

			AssertAppliesOnEnter(asset, 4, '7', () => BitConverter.Int64BitsToDouble(((JsonNumberSchema)asset.Root).Min), 1.5, 7.0);
		}

		[Test]
		public void Keys_ApplyOnEnter()
		{
			var asset = CreateAsset(root => SetUnique(root, "id", AuthorItem));

			AssertAppliesOnEnter(asset, 5, 'n', () => ((JsonArraySchema)asset.Root).UniqueKey, "id", "n");
			Assert.AreEqual(JsonOperationError.None, Validate(asset, "[]"));
		}

		[Test]
		public void PreviewOfAFile_IsBuiltOncePerImport()
		{
			var file = Import("Preview", "{ \"first\": #number }");

			Draw(file, window =>
			{
				window.Redraw();

				var preview = Get<GUIContent>(window, "_preview");
				StringAssert.Contains("first", preview.text);

				window.Redraw();
				Assert.AreSame(preview, Get<GUIContent>(window, "_preview"));

				Import("Preview", "{ \"second\": #number }");
				window.Redraw();
				StringAssert.Contains("second", Get<GUIContent>(window, "_preview").text);
			});
		}

		// "+" copies the last property, and Unity gives both the same node
		[Test]
		public void AddedProperty_GetsItsOwnNode()
		{
			var asset = CreateAsset(root =>
			{
				SetUnique(root, "id", AuthorItem);
				AddProperty(root.FindPropertyRelative("element"), "required", "inner", AuthorItem);
			});

			Edit(asset, root => root.FindPropertyRelative("element.required").arraySize++);
			Assert.AreSame(Added(2), Added(3), "Unity doesn't share them any more: SeparateNodes can go.");

			// Drawing changes nothing, but any edit in the Inspector does
			Draw(asset, window => window.Redraw());
			Assert.AreSame(Added(2), Added(3));
			AssertAppliesOnEnter(asset, 5, 'n', () => ((JsonArraySchema)asset.Root).UniqueKey, "id", "n");

			Assert.AreNotSame(Added(2), Added(3));
			Assert.AreNotSame(Added(2).Required[0].Value, Added(3).Required[0].Value);
			Assert.AreEqual(Added(2).Required[0].Key, Added(3).Required[0].Key);

			JsonObjectSchema Added(int index) => (JsonObjectSchema)((JsonObjectSchema)((JsonArraySchema)asset.Root).Element).Required[index].Value;
		}

		/// <param name="row">Of the Inspector, from the top; the root node is in the third one, and its first field in the next.</param>
		private static void AssertAppliesOnEnter<T>(JsonSchemaDescriptorAsset asset, int row, char typed, Func<T> read, T before, T after)
		{
			Draw(asset, window =>
			{
				window.Inspector.serializedObject.FindProperty("root").isExpanded = true;
				window.Redraw();

				var height = EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
				var place = new Vector2(window.position.width - 40, (row + 0.5f) * height);

				window.Send(new Event { type = EventType.MouseDown, mousePosition = place, clickCount = 1 });
				window.Send(new Event { type = EventType.MouseUp, mousePosition = place });
				Assert.IsTrue(EditorGUIUtility.editingTextField, "The click didn't reach a field.");

				window.Send(new Event { type = EventType.KeyDown, character = typed });
				Assert.AreEqual(before, read());

				window.Send(new Event { type = EventType.KeyDown, keyCode = KeyCode.Return, character = '\n' });
				Assert.AreEqual(after, read());
			});
		}

		private static void Draw(JsonSchemaDescriptor asset, Action<InspectorWindow> test)
		{
			TestUtils.RequireWindows();

			var window = InspectorWindow.Open(asset);

			try
			{
				test(window);
			}
			finally
			{
				window.Close();
			}
		}

		private static FieldInfo Field(InspectorWindow window, string name) =>
			window.Inspector.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);

		private static T Get<T>(InspectorWindow window, string name) => (T)Field(window, name).GetValue(window.Inspector);

		private static void Set(InspectorWindow window, string name, object value) =>
			Field(window, name).SetValue(window.Inspector, value);
	}
}
