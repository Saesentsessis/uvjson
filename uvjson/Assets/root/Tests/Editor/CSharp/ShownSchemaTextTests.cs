using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Saesentsessis.Editor.Json.Schema.CSharp;
using Saesentsessis.Editor.Json.Schema.Windows;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Utils;
using UnityEditor;

namespace Saesentsessis.Tests.Editor.Json.Schema.CSharp
{
	/// <summary>What the window with the schemas of C# types shows and saves, without drawing it.</summary>
	public class ShownSchemaTextTests
	{
		private const string AssetPath = "Assets/UvjsonShownTextTests.uvjsonschema";

		[TearDown]
		public void TearDown() => AssetDatabase.DeleteAsset(AssetPath);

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
	}
}
