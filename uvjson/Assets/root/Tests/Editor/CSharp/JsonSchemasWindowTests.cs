using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Saesentsessis.Editor.Json.Schema.CSharp;
using Saesentsessis.Editor.Json.Schema.Windows;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Utils;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Saesentsessis.Tests.Editor.Json.Schema.CSharp
{
	/// <summary>The window that shows the schemas of C# types. Works in batch mode, with a graphics device.</summary>
	public class JsonSchemasWindowTests
	{
		// Wide enough for these schemas without a scrollbar: Unity's allocates three strings whenever it's drawn
		private const float Width = 1000f;
		private const string AssetPath = "Assets/UvjsonWindowTests.uvjsonschema";

		private static readonly List<Type> Types = new() { typeof(BadTypes.Nested), typeof(TestTypes.Numbers), typeof(TestTypes.ShopConfig) };

		private JsonSchemasWindow _window;
		private WindowHost _host;
		private string _clipboard;

		[SetUp]
		public void SetUp()
		{
			if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
				Assert.Ignore("Windows need a graphics device.");

			_clipboard = EditorGUIUtility.systemCopyBuffer;
			_window = ScriptableObject.CreateInstance<JsonSchemasWindow>();
			_host = WindowHost.Open(_window.Draw, new Vector2(Width, 400f));
		}

		[TearDown]
		public void TearDown()
		{
			if (_host == null)
				return;

			_host.Close();
			UnityEngine.Object.DestroyImmediate(_window);
			EditorGUIUtility.systemCopyBuffer = _clipboard;
			AssetDatabase.DeleteAsset(AssetPath);
		}

		[Test]
		public void Menu_OpensTheWindow()
		{
			// It would be the one that opens
			UnityEngine.Object.DestroyImmediate(_window);

			Assert.IsTrue(EditorApplication.ExecuteMenuItem("Window/Saesentsessis/uvjson/Schemas from C#"));

			var window = Resources.FindObjectsOfTypeAll<JsonSchemasWindow>().Single();
			Assert.AreEqual("C# Schemas", window.titleContent.text);
			window.Close();
		}

		[Test]
		public void MarkedTypes_AreShownAtFirst()
		{
			_host.Redraw();
			Copy();

			var expected = MarkedTypes.Find(null)[0];
			Assert.AreEqual(GeneratedSchemas.Get(expected).Text ?? GeneratedSchemas.Get(expected).Error, EditorGUIUtility.systemCopyBuffer);
		}

		[Test]
		public void ClicksAndKeys_SelectATypeToCopy()
		{
			_window.SetTypes(Types);
			_host.Redraw();
			Copy();
			StringAssert.Contains("Nested.holders[].date: ", EditorGUIUtility.systemCopyBuffer);

			ClickRow(2);
			Copy();
			Assert.AreEqual(GeneratedSchemas.Get(typeof(TestTypes.ShopConfig)).Text, EditorGUIUtility.systemCopyBuffer);

			_host.Press(KeyCode.UpArrow);
			Copy();
			Assert.AreEqual(GeneratedSchemas.Get(typeof(TestTypes.Numbers)).Text, EditorGUIUtility.systemCopyBuffer);

			// Not past the last one
			for (var i = 0; i < 5; i++)
				_host.Press(KeyCode.DownArrow);

			Copy();
			Assert.AreEqual(GeneratedSchemas.Get(typeof(TestTypes.ShopConfig)).Text, EditorGUIUtility.systemCopyBuffer);
		}

		[Test]
		public void SelectedType_StaysWhenTypesAreReadAgain()
		{
			_window.SetTypes(Types);
			_host.Redraw();
			ClickRow(1);

			_window.SetTypes(new List<Type> { typeof(TestTypes.ShopConfig), typeof(TestTypes.Numbers) });
			Copy();
			Assert.AreEqual(GeneratedSchemas.Get(typeof(TestTypes.Numbers)).Text, EditorGUIUtility.systemCopyBuffer);
		}

		[Test]
		public void NoTypes_IsNoError()
		{
			_window.SetTypes(new List<Type>());
			_host.Redraw();
			_host.Press(KeyCode.DownArrow);
		}

		[TestCase(0, false, 8)]
		[TestCase(2, false, 10)]
		[TestCase(2, true, 22)]
		public void Redraw_AllocatesOnlyWhatUnityDoes(int row, bool unfoldsSize, int textCount)
		{
			_window.SetTypes(Types);
			_host.Redraw();
			ClickRow(row);

			if (unfoldsSize)
				_host.Click(new Vector2(332f, 34f));

			// Unity 6 allocates once for every text it draws, Unity 2022.3 doesn't
			Assert.AreEqual(CountAllocationsOfOneText() * textCount, CountAllocations(_host));
		}

		[Test]
		public void Save_WritesAFileThatImportsToTheSameSchema()
		{
			var entry = GeneratedSchemas.Get(typeof(TestTypes.ShopConfig));

			JsonSchemasWindow.Save(entry.Text, AssetPath);

			Assert.AreEqual(entry.Text, File.ReadAllText(AssetPath));
			var asset = AssetDatabase.LoadAssetAtPath<JsonSchemaDescriptor>(AssetPath);
			Assert.AreEqual(JsonUtils.SchemaToString(in entry.Schema, null, null), JsonUtils.SchemaToString(in asset.RuntimeSchema, null, null));
		}

		[TestCase(typeof(TestTypes.ShopConfig), "ShopConfig")]
		[TestCase(typeof(TestTypes.Document<List<int>>), "Document_List_Int32")]
		public void FileName_ComesFromTheType(Type type, string expected) => Assert.AreEqual(expected, JsonSchemaTextWriter.IdentifierOf(type));

		[TestCase("#number", "<Y>#number</>")]
		[TestCase("#decimal(min: -1.5, max: 2)", "<Y>#decimal</><I>(min: -1.5, max: 2)</>")]
		[TestCase("#flexible {\n\t#optional \"a\": #nullable #bool\n}", "<I>#flexible</> <0>{</>\n\t<I>#optional</> \"a\": <I>#nullable</> <Y>#bool</>\n<0>}</>")]
		[TestCase("#unique(\"a)\") [ { \"a)\": #ref(B) } ]", "<I>#unique(\"a)\")</> <0>[</> <1>{</> \"a)\": <Y>#ref(B)</> <1>}</> <0>]</>")]
		[TestCase("{ \"#bool\\\"{\": #any }", "<0>{</> \"#bool\\\"{\": <Y>#any</> <0>}</>")]
		[TestCase("{ \"<b>k\": #any }", "<0>{</> \"<<b></b>b>k\": <Y>#any</> <0>}</>")]
		[TestCase("}]\"#(#unique(\"", "<0>}</><0>]</>\"#(#unique(\"")]
		[TestCase("#unique(", "<I>#unique(</>")]
		public void Highlight_AddsColors(string text, string expected)
		{
			expected = expected.Replace("</>", JsonUtils.ColorEndingString).Replace("<Y>", JsonUtils.TypeColor).Replace("<I>", JsonUtils.InfoColor)
				.Replace("<0>", JsonUtils.ColorStrings[0]).Replace("<1>", JsonUtils.ColorStrings[1]);

			Assert.AreEqual(expected, SchemaTextHighlighter.Highlight(text));
		}

		// The text of a file and the preview of its compiled schema colour brackets alike
		[Test]
		public void Preview_ColorsBracketsByDepth()
		{
			var schema = GeneratedSchemas.Get(typeof(TestTypes.Document<TestTypes.ShopConfig>)).Schema;
			var preview = JsonUtils.SchemaToString(in schema, null, null);

			for (var depth = 0; depth < 4; depth++)
				StringAssert.Contains(JsonUtils.ColorStrings[depth] + (depth == 2 ? '[' : '{'), preview);
		}

		// Thousands of lines are many blocks, of which few are in view
		[Test]
		public void LongText_IsDrawnInParts()
		{
			var view = new SchemaTextView();
			view.SetText("{\n" + string.Concat(Enumerable.Range(0, 5000).Select(i => $"\t\"field{i}\": #number(min: 0, max: 100),\n")) + "}\n");

			var host = WindowHost.Open(view.Draw, new Vector2(500f, 300f));

			// Scrolled into the middle
			for (var i = 0; i < 100; i++)
				host.Scroll(new Vector2(100f, 100f), 50f);

			var count = CountAllocations(host);

			// Two blocks and the scrollbar
			Assert.LessOrEqual(count, 2 * CountAllocationsOfOneText() + 6);
			host.Close();
		}

		private static int CountAllocationsOfOneText()
		{
			var content = new GUIContent("text");
			var host = WindowHost.Open(rect => GUI.Label(rect, content, EditorStyles.label), new Vector2(200f, 100f));
			var count = CountAllocations(host);
			host.Close();

			return count;
		}

		private static int CountAllocations(WindowHost host)
		{
			// The first ones make the styles and what Unity keeps per control
			host.Redraw();
			host.Redraw();

			// What a window allocates, it allocates every time. Unity now and then adds something of its own
			var fewest = int.MaxValue;

			for (var i = 0; i < 5; i++)
				fewest = Math.Min(fewest, host.RedrawAndCountAllocations());

			return fewest;
		}

		// The first row starts below the line that counts the types
		private void ClickRow(int index)
		{
			var rowHeight = EditorGUIUtility.singleLineHeight + 2f;
			_host.Click(new Vector2(40f, rowHeight * (index + 1.5f) + 4f));
		}

		private void Copy() => _host.Click(new Vector2(Width - 4f - 72f - 4f - 36f, 12f));
	}
}
