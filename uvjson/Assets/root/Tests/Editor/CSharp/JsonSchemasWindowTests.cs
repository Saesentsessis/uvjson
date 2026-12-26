using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Saesentsessis.Editor.Json.Schema.CSharp;
using Saesentsessis.Editor.Json.Schema.Windows;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Tests.Editor.Json.Schema.CSharp
{
	/// <summary>The window that shows the schemas of C# types. Works in batch mode, with a graphics device. See <see cref="TestUtils.RequireWindows"/>.</summary>
	public class JsonSchemasWindowTests
	{
		// Wide enough for these schemas without a scrollbar: Unity's allocates three strings whenever it's drawn
		private const float Width = 1000f;

		private static readonly List<Type> Types = new() { typeof(BadTypes.Nested), typeof(TestTypes.Numbers), typeof(TestTypes.ShopConfig) };

		private JsonSchemasWindow _window;
		private WindowHost _host;
		private string _clipboard;

		[SetUp]
		public void SetUp()
		{
			TestUtils.RequireWindows();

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
