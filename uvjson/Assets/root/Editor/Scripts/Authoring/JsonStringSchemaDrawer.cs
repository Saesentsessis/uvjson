using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema.Authoring
{
	[CustomPropertyDrawer(typeof(JsonStringSchema))]
	public class JsonStringSchemaDrawer : PropertyDrawer
	{
		private static readonly float FieldHeight = EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
		
		public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
		{
			if (property.isExpanded == false)
				return EditorGUIUtility.singleLineHeight;
			
			return EditorGUI.GetPropertyHeight(property, label, false) + FieldHeight;
		}

		public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
		{
			EditorGUI.BeginProperty(position, label, property);

			var rect = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);

			var optionsProperty = property.FindPropertyRelative("options");
			var minProperty = property.FindPropertyRelative("min");
			var maxProperty = property.FindPropertyRelative("max");

			var options = (JsonStringOptions)optionsProperty.intValue;

			EditorGUI.BeginChangeCheck();
			EditorGUI.PropertyField(rect, optionsProperty);
			if (EditorGUI.EndChangeCheck())
				UpdateRangeValues(optionsProperty, options, minProperty, maxProperty);
			
			rect.y += FieldHeight;
			
			EditorGUI.BeginDisabledGroup((options & JsonStringOptions.CanBeEmpty) != 0 || (options & JsonStringOptions.MinLength) == 0);

			EditorGUI.PropertyField(rect, minProperty);
			
			EditorGUI.EndDisabledGroup();
			
			rect.y += FieldHeight;
			
			EditorGUI.BeginDisabledGroup((options & JsonStringOptions.MaxLength) == 0);
			
			EditorGUI.PropertyField(rect, maxProperty);
			
			EditorGUI.EndDisabledGroup();
			
			EditorGUI.EndProperty();
		}
		
		private static void UpdateRangeValues(SerializedProperty optionsProperty, JsonStringOptions oldOptions,
			SerializedProperty minProperty, SerializedProperty maxProperty)
		{
			var newOptions = (JsonStringOptions)optionsProperty.intValue;

			if ((oldOptions & JsonStringOptions.CanBeEmpty) != (newOptions & JsonStringOptions.CanBeEmpty)
			    && (newOptions & JsonStringOptions.CanBeEmpty) != 0)
				minProperty.uintValue = 0;
			
			if ((oldOptions & JsonStringOptions.MinLength) != (newOptions & JsonStringOptions.MinLength))
				minProperty.uintValue = 0;

			if ((oldOptions & JsonStringOptions.MaxLength) != (newOptions & JsonStringOptions.MaxLength))
				maxProperty.uintValue = (newOptions & JsonStringOptions.MaxLength) != 0 ? int.MaxValue : 0U;
		}
	}
}