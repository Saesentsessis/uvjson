using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Authoring;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Tests.Editor.Json.Schema.Authoring
{
	/// <summary>The Inspector of symbols shows their names together with those of the schema in the same file.</summary>
	public class SymbolsInspectorTests
	{
		private const string AssetPath = "Assets/UvjsonSymbolsInspectorTests.uvjsonschema";
		private const string Text = "{ \"UseStyle\": #anchor(Style) { \"StyleName\": #string }, \"other\": #ref(Style), \"UseColor\": { \"StyleName\": #bool } }";

		[TearDown]
		public void TearDown() => AssetDatabase.DeleteAsset(AssetPath);

		[Test]
		public void Names_AreJoined()
		{
			Draw(Text, window =>
			{
				CollectionAssert.AreEqual(new[] { ("Style", "object, node 1") }, Names(window, "_nodeNames"));
				CollectionAssert.AreEqual(new[] { ("other", "1 object"), ("StyleName", "2 objects"), ("UseColor", "1 object"), ("UseStyle", "1 object") },
					Names(window, "_propertyNames"));

			});
		}

		[TestCase(true, "29 bytes", "Names: 8 bytes, 1 \u00d7 8 bytes", "Named nodes: 8 bytes, 1 \u00d7 8 bytes", "Text: 5 bytes, UTF-8, without the names of properties", "Header: 8 bytes, ")]
		[TestCase(false, "241 bytes", "Nodes: 120 bytes, 5 \u00d7 24 bytes", "Properties: 80 bytes, 5 \u00d7 16 bytes", "Property names: 25 bytes, UTF-8 text", "Header: 16 bytes, ")]
		public void Size_IsSplitByType(bool isSymbols, string total, params string[] parts)
		{
			Draw(Text, window =>
			{
				var size = Get<object>(window.Inspector, "_size");
				var lines = Get<Array>(size, "_parts").Cast<object>().Select(part => $"{Line(part, "Name")}: {Line(part, "Size")}, {Line(part, "Detail")}");

				Assert.AreEqual(total, Get<GUIContent>(size, "_total").text);
				CollectionAssert.AreEqual(parts, lines);

				Field(size, "_isUnfolded").SetValue(size, true);
				window.Redraw();
			}, isSymbols);
		}

		private static string Line(object part, string field) => ((GUIContent)part.GetType().GetField(field).GetValue(part)).text;

		// Each byte once, although names share some
		[Test]
		public void Text_IsTheStoredOne()
		{
			Draw(Text, window =>
			{
				var shown = Regex.Replace(Get<GUIContent>(window.Inspector, "_text").text, "<[^>]*>", "");

				StringAssert.StartsWith("Style", shown);
				StringAssert.Contains("UseStyleName", shown);
				Assert.AreEqual("Style".Length + "UseStyleName".Length + "other".Length + "UseColor".Length, shown.Length);
			});
		}

		[Test]
		public void Text_IsBuiltOncePerImport()
		{
			Draw(Text, window =>
			{
				var text = Get<GUIContent>(window.Inspector, "_text");

				window.Redraw();
				window.Redraw();
				Assert.AreSame(text, Get<GUIContent>(window.Inspector, "_text"));
			});
		}

		// The Inspector of an imported asset is disabled
		[Test]
		public void Lists_UnfoldWithAClick()
		{
			Draw(Text, window =>
			{
				var list = Get<object>(window.Inspector, "_propertyNames");

				for (var y = 2; y < 300 && Get<bool>(list, "_isUnfolded") == false; y += 6)
				{
					foreach (var type in new[] { EventType.MouseDown, EventType.MouseUp })
						window.Send(new Event { type = type, button = 0, clickCount = 1, mousePosition = new Vector2(40, y) });
				}

				Assert.IsTrue(Get<bool>(list, "_isUnfolded"));
				window.Redraw();
			});
		}

		[Test]
		public void ManyNames_CanBeScrolled()
		{
			Draw("{" + string.Join(",", Enumerable.Range(0, 5000).Select(i => $"\"name_{i}\": #bool")) + "}", window =>
			{
				var list = Get<object>(window.Inspector, "_propertyNames");

				Field(list, "_isUnfolded").SetValue(list, true);
				Assert.AreEqual(5000, Names(window, "_propertyNames").Length);

				foreach (var position in new[] { 0f, 1000f, 1e9f })
				{
					Field(list, "_scrollPosition").SetValue(list, new Vector2(0f, position));
					window.Redraw();
				}

				Assert.Less(Get<GUIContent>(window.Inspector, "_text").text.Length, 16383);
			});
		}

		// It isn't a tag, and has to be seen
		[Test]
		public void NameWithATag_IsShownAsItIs()
		{
			Draw("{ \"<b>\": #bool, \"plain\": #bool }", window =>
			{
				Assert.AreEqual("<b>plain", Get<GUIContent>(window.Inspector, "_text").text);
				Assert.IsFalse(Get<GUIStyle>(window.Inspector, "_textStyle").richText);
			});
		}

		private static void Draw(string schemaText, Action<InspectorWindow> test, bool isSymbols = true)
		{
			if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
				Assert.Ignore("Needs a graphics device.");

			File.WriteAllText(AssetPath, schemaText);
			AssetDatabase.ImportAsset(AssetPath);

			var importer = AssetImporter.GetAtPath(AssetPath);

			using (var serialized = new SerializedObject(importer))
			{
				serialized.FindProperty("produceSymbolsAsset").boolValue = true;
				serialized.ApplyModifiedPropertiesWithoutUndo();
			}

			importer.SaveAndReimport();

			var window = InspectorWindow.Open(isSymbols
				? AssetDatabase.LoadAllAssetsAtPath(AssetPath).OfType<JsonSchemaSymbolsDataBlob>().Single()
				: AssetDatabase.LoadMainAssetAtPath(AssetPath));

			try
			{
				window.Redraw();
				test(window);
			}
			finally
			{
				window.Close();
			}
		}

		private static (string, string)[] Names(InspectorWindow window, string list) =>
			Get<(string, string)[]>(Get<object>(window.Inspector, list), "_names");

		private static T Get<T>(object target, string name) => (T)Field(target, name).GetValue(target);

		private static FieldInfo Field(object target, string name) =>
			target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
	}
}
