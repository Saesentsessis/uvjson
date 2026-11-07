using System;
using System.Text;
using Saesentsessis.Json.Schema.Authoring;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema.Authoring
{
	[CustomEditor(typeof(JsonSchemaSymbolsDataBlob))]
	public class JsonSchemaSymbolsDataBlobEditor : UnityEditor.Editor
	{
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

		private GUIStyle _coloredTextArea;

		public override unsafe void OnInspectorGUI()
		{
			DrawDefaultInspector();
			
			var typedTarget = (JsonSchemaSymbolsDataBlob)target;

			ref readonly var symbols = ref typedTarget.Symbols;
			
			EditorGUILayout.LabelField($"{symbols.HashToRangeMap.Count} names", $"{typedTarget.ByteSize} bytes", EditorStyles.miniLabel);
			
			var builder = new StringBuilder();
			var charPtr = (char*)UnsafeUtility.Malloc(typedTarget.ByteSize, sizeof(char), Allocator.Temp);

			try
			{
				var colorIndex = 0;
				foreach (var pair in symbols.HashToRangeMap)
				{
					ref readonly var range = ref pair.Value;

					Unicode.Utf8ToUtf16(symbols.GetElementAt(range.start), range.length, charPtr, out var length,
						typedTarget.ByteSize);

					var span = new ReadOnlySpan<char>(charPtr, length);
					
					builder.Append(ColorStrings[colorIndex % ColorStrings.Length]).Append(span).Append(EndColorString);
					colorIndex++;
				}
			}
			finally
			{
				UnsafeUtility.Free(charPtr, Allocator.Temp);
			}
			
			var payload = builder.ToString();
			var guiContent = new GUIContent(payload);
			
			_coloredTextArea ??= new GUIStyle(EditorStyles.textArea)
			{
				richText = true,
			};
			
			var height = _coloredTextArea.CalcHeight(guiContent, EditorGUIUtility.currentViewWidth);
			height += EditorGUIUtility.standardVerticalSpacing;
			var rect = EditorGUILayout.GetControlRect(false, height);

			var state = GUI.enabled;
			EditorGUI.EndDisabledGroup();
			EditorGUI.SelectableLabel(rect, payload, _coloredTextArea);
			if (state == false)
				EditorGUI.BeginDisabledGroup(true);
		}
	}
}