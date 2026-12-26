using System.Collections.Generic;
using System.Linq;
using System.Text;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema.Inspectors
{
	/// <summary>
	/// Shows the names of nodes, which the symbols hold, together with those of properties, which the schema in the same file does:
	/// first all text as it is stored, then the names.
	/// </summary>
	[CustomEditor(typeof(JsonSchemaSymbolsDataBlob))]
	internal class JsonSchemaSymbolsDataBlobEditor : UnityEditor.Editor
	{
		// Unity draws at most 16,383 characters, these tags included
		private const int MaxTextLength = 16000;

		private const string EndColorString = "</color>";

		private static readonly string[] ColorStrings =
		{
			"<color=#ff707c>",
			"<color=#ffd35c>",
			"<color=#aae07b>",
			"<color=#ffb35c>",
			"<color=#7c92f3>",
			"<color=#ae7cf3>",
			"<color=#ffe39c>",
			"<color=#ffc182>",
			"<color=#f9dce8>",
			"<color=#fca7b8>",
			"<color=#e36db2>",
			"<color=#67b6da>",
			"<color=#88d5d7>",
			"<color=#b3e3f4>",
			"<color=#b5d9b8>",
		};

		private readonly SizeBreakdown _size = new();
		private readonly SchemaNameList _nodeNames = new("Nodes");
		private readonly SchemaNameList _propertyNames = new("Properties");

		// Built again only after an import
		private GUIContent _text;
		private uint _importVersion;
		private float _textWidth;
		private float _textHeight;
		private GUIStyle _textStyle;

		public override void OnInspectorGUI()
		{
			DrawDefaultInspector();

			var importVersion = AssetDatabase.GlobalArtifactDependencyVersion;

			if (_text == null || _importVersion != importVersion)
			{
				ReadNames((JsonSchemaSymbolsDataBlob)target);
				_importVersion = importVersion;
			}

			// An imported asset can't be edited, but selected and unfolded
			var wasEnabled = GUI.enabled;
			GUI.enabled = true;

			_size.Draw();
			DrawText();
			_nodeNames.Draw();
			_propertyNames.Draw();

			GUI.enabled = wasEnabled;
		}

		private void DrawText()
		{
			var width = EditorGUIUtility.currentViewWidth;

			if (_textWidth != width)
			{
				_textWidth = width;
				_textHeight = _textStyle.CalcHeight(_text, width) + EditorGUIUtility.standardVerticalSpacing;
			}

			var rect = EditorGUILayout.GetControlRect(false, _textHeight);
			EditorGUI.SelectableLabel(rect, _text.text, _textStyle);
		}

		private void ReadNames(JsonSchemaSymbolsDataBlob blob)
		{
			ref readonly var symbols = ref blob.Symbols;

			var descriptor = AssetDatabase.LoadAssetAtPath<JsonSchemaDescriptor>(AssetDatabase.GetAssetPath(blob));
			var schema = descriptor != null ? descriptor.RuntimeSchema : default;

			var nodeText = symbols.Text.ToArray();
			var nodeRanges = new List<RangeInt>();

			foreach (var pair in symbols.HashToRangeMap)
				nodeRanges.Add(pair.Value);

			var nodeNames = new List<(string, string)>();

			foreach (var pair in symbols.NodeToRangeMap)
				nodeNames.Add((TextOf(nodeText, pair.Value), DescribeNode(in schema, pair.Key)));

			var keyText = schema.IsCreated ? schema.Keys.ToArray() : System.Array.Empty<byte>();
			var keyRanges = new Dictionary<(int, int), int>();

			if (schema.IsCreated)
			{
				foreach (var property in schema.Properties)
				{
					keyRanges.TryGetValue((property.KeyOffset, property.KeyLength), out var count);
					keyRanges[(property.KeyOffset, property.KeyLength)] = count + 1;
				}
			}

			_nodeNames.SetNames(nodeNames);
			_propertyNames.SetNames(keyRanges.Select(pair => (TextOf(keyText, new RangeInt(pair.Key.Item1, pair.Key.Item2)),
				pair.Value == 1 ? "1 object" : $"{pair.Value} objects")));

			// The property names are part of the schema's size
			_size.SetParts(
				SizeBreakdown.Items("Names", symbols.HashToRangeMap.Count, UnsafeUtility.SizeOf<RangeInt>()),
				SizeBreakdown.Items("Named nodes", symbols.NodeToRangeMap.Count, UnsafeUtility.SizeOf<int2>()),
				("Text", nodeText.Length, "UTF-8, without the names of properties"),
				("Header", blob.ByteSize - nodeText.Length - symbols.HashToRangeMap.Count * UnsafeUtility.SizeOf<RangeInt>() -
				           symbols.NodeToRangeMap.Count * UnsafeUtility.SizeOf<int2>(), string.Empty));

			SetText(new[] { (nodeText, nodeRanges), (keyText, keyRanges.Keys.Select(key => new RangeInt(key.Item1, key.Item2)).ToList()) });
		}

		private static string DescribeNode(in NativeJsonSchema schema, int index)
		{
			return schema.IsCreated && index < schema.Nodes.Length
				? $"{schema.Nodes[index].Type.ToString().ToLowerInvariant()}, node {index}"
				: $"node {index}";
		}

		private static string TextOf(byte[] text, RangeInt range) => Encoding.UTF8.GetString(text, range.start, range.length);

		// The stored text, where names share parts of it. The colour changes where a name goes on after the end of all before it
		private void SetText(IEnumerable<(byte[] Text, List<RangeInt> Ranges)> parts)
		{
			var pieces = new List<string>();
			var length = 0;
			var isCut = false;

			foreach (var (text, ranges) in parts)
			{
				var end = 0;

				foreach (var range in ranges.OrderBy(range => range.start).ThenByDescending(range => range.length))
				{
					if (range.end <= end)
						continue;

					length += range.end - end + ColorStrings[0].Length + EndColorString.Length;

					if (length > MaxTextLength)
					{
						isCut = true;
						break;
					}

					pieces.Add(Encoding.UTF8.GetString(text, end, range.end - end));
					end = range.end;
				}
			}

			// A name could be a tag. Without colours it's shown as it is
			var isRich = pieces.Any(piece => piece.Contains('<')) == false;
			var builder = new StringBuilder();

			for (var i = 0; i < pieces.Count; i++)
			{
				if (isRich)
					builder.Append(ColorStrings[i % ColorStrings.Length]).Append(pieces[i]).Append(EndColorString);
				else
					builder.Append(pieces[i]);
			}

			if (isCut)
				builder.Append(" ...");

			_text = new GUIContent(builder.ToString());
			_textStyle = new GUIStyle(EditorStyles.textArea) { richText = isRich, wordWrap = true };
			_textWidth = 0f;
		}
	}
}
