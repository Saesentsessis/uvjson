using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Utils;
using Unity.Collections.LowLevel.Unsafe;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema.Inspectors
{
	[CustomEditor(typeof(JsonSchemaDescriptor), true)]
	internal class JsonSchemaDescriptorEditor : UnityEditor.Editor
	{
		private GUIStyle _coloredLabel;

		// Built again only after an import or a change
		private GUIContent _preview;
		private uint _previewImportVersion;
		private int _previewDirtyCount;
		private float _previewWidth;
		private float _previewHeight;
		
		private readonly SizeBreakdown _size = new();

		public override void OnInspectorGUI()
		{
			DrawDefaultInspector();

			BuildPreview((JsonSchemaDescriptor)target);

			// An imported asset can't be edited, but selected and unfolded
			var wasEnabled = GUI.enabled;
			GUI.enabled = true;

			_size.Draw();

			var rect = EditorGUILayout.GetControlRect(false, _previewHeight);

			_coloredLabel ??= new GUIStyle(EditorStyles.label)
			{
				richText = true
			};

			EditorGUI.DrawRect(rect, new Color(0, 0, 0, 0.25f));
			EditorGUI.SelectableLabel(rect, _preview.text, _coloredLabel);

			GUI.enabled = wasEnabled;
		}

		private void BuildPreview(JsonSchemaDescriptor descriptor)
		{
			var importVersion = AssetDatabase.GlobalArtifactDependencyVersion;
			var dirtyCount = EditorUtility.GetDirtyCount(descriptor);
			var width = EditorGUIUtility.currentViewWidth;

			if (_preview == null || _previewImportVersion != importVersion || _previewDirtyCount != dirtyCount)
			{
				_preview = new GUIContent(PrintSchema(descriptor));
				_size.SetSchema(in descriptor.RuntimeSchema, descriptor is JsonSchemaDataBlob ? UnsafeUtility.SizeOf<JsonSchemaDataBlob.Header>() : 0);
				_previewImportVersion = importVersion;
				_previewDirtyCount = dirtyCount;
			}
			else if (_previewWidth == width)
				return;

			_previewWidth = width;
			_previewHeight = GUI.skin.label.CalcHeight(_preview, width);
		}

		private static string PrintSchema(JsonSchemaDescriptor descriptor)
		{
			ref readonly var schema = ref descriptor.RuntimeSchema;

			foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(descriptor)))
			{
				if (asset is JsonSchemaSymbolsDataBlob blob)
					return JsonUtils.SchemaToString(in schema, in blob.Symbols);
			}

			return JsonUtils.SchemaToString(in schema, null, null);
		}
	}
}