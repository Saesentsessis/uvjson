using System;
using System.Collections.Generic;
using Saesentsessis.Editor.Json.Schema.Authoring;
using Saesentsessis.Editor.Json.Schema.Inspectors;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Utils;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema
{
	/// <summary>
	/// Shows what the asset compiles to. The texts are built when the schema has been compiled again, not on every event, and
	/// only in layout events: the events between two of them have to draw the same controls.
	/// </summary>
	[CustomEditor(typeof(JsonSchemaDescriptorAsset))]
	public class JsonSchemaDescriptorAssetEditor : UnityEditor.Editor
	{
		private const float ButtonWidth = 16f;
		private const float CheckboxWidth = 88f;

		private bool _schemaExpanded;
		private bool _autoRefresh;
		private GUIStyle _coloredLabel;

		// What the error was looked for in
		private bool _isErrorKnown;
		private int _checkedChangeCount;
		private uint _checkedImportVersion;
		private string _error;

		// Of the schema's compilation with this number
		private int _shownCompileCount = -1;
		private GUIContent _preview;

		private readonly SizeBreakdown _size = new();
		private bool _isSizeShown;
		private bool _isPreviewShown;
		private float _previewWidth;
		private float _previewHeight;

		public override void OnInspectorGUI()
		{
			if (DrawDefaultInspector())
				SeparateNodes(serializedObject);

			var typedTarget = (JsonSchemaDescriptorAsset)target;

			if (Event.current.type == EventType.Layout)
				Refresh(typedTarget);

			if (_error != null)
			{
				EditorGUILayout.HelpBox(_error, MessageType.Error);
				return;
			}

			DrawSummary(typedTarget);

			if (_isSizeShown)
				_size.Draw();

			if (_isPreviewShown)
				DrawPreview();
		}

		/// <summary>
		/// "+" on a list of properties copies the last one, and Unity gives both the same node, so that an edit of one changes the other.
		/// Gives every place a node of its own.
		/// </summary>
		internal static void SeparateNodes(SerializedObject asset)
		{
			var seen = new HashSet<long>();
			var property = asset.FindProperty("root");
			bool enterChildren;

			do
			{
				if (property.propertyType == SerializedPropertyType.ManagedReference && property.managedReferenceValue is { } node &&
				    seen.Add(property.managedReferenceId) == false)
				{
					// With the nodes in it, which are the next ones here
					property.managedReferenceValue = SubclassPickerDrawer.CopyOf(node);
					seen.Add(property.managedReferenceId);
				}

				enterChildren = property.propertyType != SerializedPropertyType.String;
			} while (property.NextVisible(enterChildren));

			asset.ApplyModifiedProperties();
		}

		private void Refresh(JsonSchemaDescriptorAsset asset)
		{
			FindError(asset);

			// Every change of the asset drops its compiled schema
			if (_autoRefresh && _error == null && asset.IsRuntimeSchemaCreated == false)
				Compile(asset);

			_isPreviewShown = _error == null && _schemaExpanded && asset.IsRuntimeSchemaCreated;

			_isSizeShown = _error == null && asset.IsRuntimeSchemaCreated;

			if (asset.IsRuntimeSchemaCreated == false)
			{
				_shownCompileCount = -1;
				return;
			}

			if (_shownCompileCount != asset.CompileCount)
			{
				_shownCompileCount = asset.CompileCount;
				_preview = null;
				_size.SetSchema(in asset.RuntimeSchema);
			}

			if (_isPreviewShown)
				BuildPreview(asset);
		}

		// The error can be in a schema or a file that this one refers to
		private void FindError(JsonSchemaDescriptorAsset asset)
		{
			var changeCount = JsonSchemaDescriptorAsset.ChangeCount;
			var importVersion = AssetDatabase.GlobalArtifactDependencyVersion;

			if (_isErrorKnown && _checkedChangeCount == changeCount && _checkedImportVersion == importVersion)
				return;

			_isErrorKnown = true;
			_checkedChangeCount = changeCount;
			_checkedImportVersion = importVersion;
			asset.TryGetError(out _error);
		}

		private void Compile(JsonSchemaDescriptorAsset asset)
		{
			try
			{
				asset.ResetSchema();
			}
			catch (ArgumentException exception)
			{
				_error = exception.Message;
			}
		}

		private void BuildPreview(JsonSchemaDescriptorAsset asset)
		{
			var width = EditorGUIUtility.currentViewWidth;

			if (_preview != null && _previewWidth == width)
				return;

			_preview ??= new GUIContent(JsonUtils.SchemaToString(in asset.RuntimeSchema, asset.NodeNameMap, asset.PropertyNameMap));
			_previewWidth = width;
			_previewHeight = GUI.skin.label.CalcHeight(_preview, width);
		}

		private void DrawSummary(JsonSchemaDescriptorAsset asset)
		{
			var rect = EditorGUI.IndentedRect(EditorGUILayout.GetControlRect());
			var buttonRect = new Rect(rect.x + rect.width - ButtonWidth, rect.y, ButtonWidth, rect.height);
			var toggleRect = new Rect(buttonRect.x - CheckboxWidth, rect.y, CheckboxWidth, rect.height);
			rect.width -= ButtonWidth + CheckboxWidth;

			if (_isSizeShown == false)
				EditorGUI.LabelField(new Rect(rect.x + EditorGUIUtility.labelWidth, rect.y, rect.width - EditorGUIUtility.labelWidth, rect.height),
					"not compiled", EditorStyles.miniLabel);

			_schemaExpanded = EditorGUI.Foldout(rect, _schemaExpanded, "Runtime Schema", true);
			_autoRefresh = EditorGUI.ToggleLeft(toggleRect, "auto refresh", _autoRefresh);

			// A field that applied its value on this click may have brought an error, which the next event shows
			if (GUI.Button(buttonRect, "R") && asset.TryGetError(out _) == false)
				Compile(asset);
		}

		private void DrawPreview()
		{
			var rect = EditorGUILayout.GetControlRect(false, _previewHeight);

			_coloredLabel ??= new GUIStyle(EditorStyles.label)
			{
				richText = true
			};

			EditorGUI.DrawRect(rect, new Color(0, 0, 0, 0.25f));
			EditorGUI.SelectableLabel(rect, _preview.text, _coloredLabel);
		}
	}
}
