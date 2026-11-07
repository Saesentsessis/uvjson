using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Runtime;
using Saesentsessis.Json.Schema.Utils;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema
{
	[CustomEditor(typeof(JsonSchemaDescriptorAsset))]
	public class JsonSchemaDescriptorAssetEditor : UnityEditor.Editor
	{
		private const float ButtonWidth = 16f;
		private const float CheckboxWidth = 88f;

		private bool _schemaExpanded;
		private bool _autoRefresh;
		private GUIStyle _coloredLabel;

		public override void OnInspectorGUI()
		{
			var hasChanged = DrawDefaultInspector();
			
			var typedTarget = (JsonSchemaDescriptorAsset)target;

			if (typedTarget.IsRuntimeSchemaCreated == false)
				return;

			ref readonly var schema = ref typedTarget.RuntimeSchema;
			
			var rect = EditorGUI.IndentedRect(EditorGUILayout.GetControlRect());
			var buttonRect = new Rect(rect.x + rect.width - ButtonWidth, rect.y, ButtonWidth, rect.height);
			var toggleRect = new Rect(buttonRect.x - CheckboxWidth, rect.y, CheckboxWidth, rect.height);
			rect.width -= ButtonWidth + CheckboxWidth;
			var labelWidth = EditorGUIUtility.labelWidth;
			
			var halfRect = new Rect(rect.x + labelWidth, rect.y, (rect.width - labelWidth) / 3, rect.height);
			
			EditorGUI.LabelField(halfRect, $"{schema.Nodes.Length} nodes", EditorStyles.miniLabel);
			
			halfRect.x += halfRect.width;
			EditorGUI.LabelField(halfRect, $"{schema.Properties.Length} props", EditorStyles.miniLabel);
			
			var approxSize = math.max(schema.Nodes.Length * UnsafeUtility.SizeOf<RuntimeJsonSchemaNode>(), 64)
				+ math.max(schema.Properties.Length * UnsafeUtility.SizeOf<RuntimeJsonSchemaProperty>(), 64);
			halfRect.x += halfRect.width;
			EditorGUI.LabelField(halfRect, $"{approxSize} bytes", EditorStyles.miniLabel);
			
			_schemaExpanded = EditorGUI.Foldout(rect, _schemaExpanded, "Runtime Schema", true);

			EditorGUI.BeginChangeCheck();
			_autoRefresh = EditorGUI.ToggleLeft(toggleRect, "auto refresh", _autoRefresh);
			hasChanged |= EditorGUI.EndChangeCheck();
			
			if (GUI.Button(buttonRect, "R") || (_autoRefresh && hasChanged))
				typedTarget.ResetSchema();

			if (_schemaExpanded == false)
				return;
			
			var json = JsonUtils.SchemaToString(in schema, typedTarget.NodeNameMap, typedTarget.PropertyNameMap);
			var content = new GUIContent(json);
			
			var height = GUI.skin.label.CalcHeight(content, EditorGUIUtility.currentViewWidth);

			rect = EditorGUILayout.GetControlRect(false, height);

			_coloredLabel ??= new GUIStyle(EditorStyles.label)
			{
				richText = true
			};

			EditorGUI.DrawRect(rect, new Color(0, 0, 0, 0.25f));
			EditorGUI.SelectableLabel(rect, json, _coloredLabel);
		}
	}
}