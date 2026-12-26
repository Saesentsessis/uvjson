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
		private static readonly GUIContent NullableLabel = new GUIContent("Nullable", "Null is accepted too: #nullable in a .uvjsonschema.");
		
		public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
		{
			// The options, the minimum, the maximum and whether it is nullable
			return 4 * FieldHeight - EditorGUIUtility.standardVerticalSpacing;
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
			
			EditorGUI.BeginDisabledGroup((options & JsonStringOptions.MinLength) == 0);

			DelayedFields.Integer(rect, minProperty, 0, int.MaxValue);
			
			EditorGUI.EndDisabledGroup();
			
			rect.y += FieldHeight;
			
			EditorGUI.BeginDisabledGroup((options & JsonStringOptions.MaxLength) == 0);
			
			DelayedFields.Integer(rect, maxProperty, 0, int.MaxValue);
			
			EditorGUI.EndDisabledGroup();

			rect.y += FieldHeight;

			EditorGUI.PropertyField(rect, property.FindPropertyRelative("nullable"), NullableLabel);

			EditorGUI.EndProperty();
		}
		
		private static void UpdateRangeValues(SerializedProperty optionsProperty, JsonStringOptions oldOptions,
			SerializedProperty minProperty, SerializedProperty maxProperty)
		{
			var newOptions = (JsonStringOptions)optionsProperty.intValue;

			// The two exclude each other: a minimum that was just ticked replaces "can be empty", otherwise the minimum goes
			if ((newOptions & JsonStringOptions.CanBeEmpty) != 0 && (newOptions & JsonStringOptions.MinLength) != 0)
			{
				newOptions &= (oldOptions & (JsonStringOptions.CanBeEmpty | JsonStringOptions.MinLength)) == JsonStringOptions.CanBeEmpty
					? ~JsonStringOptions.CanBeEmpty
					: ~JsonStringOptions.MinLength;
				optionsProperty.intValue = (int)newOptions;
			}

			// Strings have at least one character unless they can be empty
			if ((oldOptions & JsonStringOptions.MinLength) != (newOptions & JsonStringOptions.MinLength))
				minProperty.uintValue = (newOptions & JsonStringOptions.MinLength) != 0 ? 1U : 0U;

			if ((oldOptions & JsonStringOptions.MaxLength) != (newOptions & JsonStringOptions.MaxLength))
				maxProperty.uintValue = (newOptions & JsonStringOptions.MaxLength) != 0 ? int.MaxValue : 0U;
		}
	}
}