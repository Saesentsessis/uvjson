using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Runtime;
using Saesentsessis.Json.Schema.Utils;
using Unity.Collections.LowLevel.Unsafe;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema
{
	[CustomEditor(typeof(JsonSchemaDescriptor), true)]
	public class JsonSchemaDescriptorEditor : UnityEditor.Editor
	{
		private GUIStyle _coloredLabel;
		
		public override void OnInspectorGUI()
		{	
			DrawDefaultInspector();
			
			var typedTarget = (JsonSchemaDescriptor)target;

			ref readonly var schema = ref typedTarget.RuntimeSchema;
			
			var rect = EditorGUI.IndentedRect(EditorGUILayout.GetControlRect());
			var labelWidth = EditorGUIUtility.labelWidth;
			
			var halfRect = new Rect(rect.x + labelWidth, rect.y, (rect.width - labelWidth) / 3, rect.height);
			
			EditorGUI.LabelField(halfRect, $"{schema.Nodes.Length} nodes", EditorStyles.miniLabel);
			
			halfRect.x += halfRect.width;
			EditorGUI.LabelField(halfRect, $"{schema.Properties.Length} props", EditorStyles.miniLabel);
			
			var approxSize = schema.Nodes.Length * UnsafeUtility.SizeOf<RuntimeJsonSchemaNode>()
			                 + schema.Properties.Length * UnsafeUtility.SizeOf<RuntimeJsonSchemaProperty>() + 8;
			halfRect.x += halfRect.width;
			EditorGUI.LabelField(halfRect, $"{approxSize} bytes", EditorStyles.miniLabel);
			
			EditorGUI.LabelField(rect, "Runtime Schema");

			EditorGUI.BeginChangeCheck();

			var path = AssetDatabase.GetAssetPath(typedTarget);
			var assets = AssetDatabase.LoadAllAssetsAtPath(path);

			string json = null;
			
			foreach (var asset in assets)
				if (asset is JsonSchemaSymbolsDataBlob blob)
				{
					json = JsonUtils.SchemaToString(in schema, in blob.Symbols);
					break;
				}

			json ??= JsonUtils.SchemaToString(in schema, null, null);
			var content = new GUIContent(json);
			
			var height = GUI.skin.label.CalcHeight(content, EditorGUIUtility.currentViewWidth);

			rect = EditorGUILayout.GetControlRect(false, height);

			_coloredLabel ??= new GUIStyle(EditorStyles.label)
			{
				richText = true
			};

			EditorGUI.EndDisabledGroup();
			EditorGUI.DrawRect(rect, new Color(0, 0, 0, 0.25f));
			EditorGUI.SelectableLabel(rect, json, _coloredLabel);
			EditorGUI.BeginDisabledGroup(true);
		}
	}
}