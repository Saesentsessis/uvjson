using Saesentsessis.Editor.Json.Schema.Importing;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema.Inspectors
{
	[CustomEditor(typeof(JsonSchemaImporter))]
	internal class JsonSchemaImporterEditor : ScriptedImporterEditor
	{
		public override void OnInspectorGUI()
		{
			DrawDefaultInspector();
			
			serializedObject.Update();
			
			var property = serializedObject.FindProperty("references");

			if (property == null || property.arraySize == 0)
			{
				serializedObject.ApplyModifiedProperties();
				ApplyRevertGUI();
				return;
			}

			EditorGUILayout.Space();
			EditorGUILayout.LabelField("Schema Dependencies", EditorStyles.boldLabel);

			for (var i = 0; i < property.arraySize; i++)
			{
				var element = property.GetArrayElementAtIndex(i);
                
				// Explicitly find the fields by name (Immune to struct changes)
				var aliasProp = element.FindPropertyRelative("alias");
				var targetProp = element.FindPropertyRelative("target");

				// If either property wasn't found (due to renaming), skip to prevent errors
				if (aliasProp == null || targetProp == null) 
					continue;

				// Draw the target field, but use the alias string as its label!
				var content = new GUIContent(aliasProp.stringValue);
				EditorGUILayout.PropertyField(targetProp, content);
			}
			
			serializedObject.ApplyModifiedProperties();
			
			ApplyRevertGUI();
		}
	}
}