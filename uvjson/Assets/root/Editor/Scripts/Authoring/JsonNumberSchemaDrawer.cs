using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Unity.Collections.LowLevel.Unsafe;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema.Authoring
{
	[CustomPropertyDrawer(typeof(JsonNumberSchema))]
	public class JsonNumberSchemaDrawer : PropertyDrawer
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

			var options = (JsonNumberOptions)optionsProperty.intValue;
			
			EditorGUI.BeginChangeCheck();
			EditorGUI.PropertyField(rect, optionsProperty);
			if (EditorGUI.EndChangeCheck())
				UpdateRangeValues(optionsProperty, options, minProperty, maxProperty);

			rect.y += FieldHeight;

			EditorGUI.BeginDisabledGroup((options & JsonNumberOptions.MinBound) == 0);

			if ((options & JsonNumberOptions.WholeNumber) == 0)
			{
				var min = minProperty.longValue;

				EditorGUI.BeginChangeCheck();
				var newMin = EditorGUI.DoubleField(rect, "Min", UnsafeUtility.As<long, double>(ref min));
				if (EditorGUI.EndChangeCheck())
					minProperty.longValue = UnsafeUtility.As<double, long>(ref newMin);
			}
			else
				EditorGUI.PropertyField(rect, minProperty);
			
			EditorGUI.EndDisabledGroup();
			
			rect.y += FieldHeight;
			
			EditorGUI.BeginDisabledGroup((options & JsonNumberOptions.MaxBound) == 0);

			if ((options & JsonNumberOptions.WholeNumber) == 0)
			{
				var max = maxProperty.longValue;
				
				EditorGUI.BeginChangeCheck();
				var newMax = EditorGUI.DoubleField(rect, "Max", UnsafeUtility.As<long, double>(ref max));
				if (EditorGUI.EndChangeCheck())
					maxProperty.longValue = UnsafeUtility.As<double, long>(ref newMax);
			}
			else
				EditorGUI.PropertyField(rect, maxProperty);
			
			EditorGUI.EndDisabledGroup();
			
			EditorGUI.EndProperty();
		}

		private static void UpdateRangeValues(SerializedProperty optionsProperty, JsonNumberOptions oldOptions,
			SerializedProperty minProperty, SerializedProperty maxProperty)
		{
			var newOptions = (JsonNumberOptions)optionsProperty.intValue;

			if ((oldOptions & JsonNumberOptions.WholeNumber) != (newOptions & JsonNumberOptions.WholeNumber))
			{
				if ((newOptions & JsonNumberOptions.MinBound) != 0)
					minProperty.longValue = (newOptions & JsonNumberOptions.WholeNumber) != 0
						? long.MinValue
						: -0x7FEFFFFFFFFFFFFF; // Hex of double.MinValue
				else
					minProperty.longValue = 0;

				if ((newOptions & JsonNumberOptions.MaxBound) != 0)
					maxProperty.longValue = (newOptions & JsonNumberOptions.WholeNumber) != 0
						? long.MaxValue
						: 0x7FEFFFFFFFFFFFFF; // Hex of double.MaxValue
				else
					maxProperty.longValue = 0;

				return;
			}
			
			if ((oldOptions & JsonNumberOptions.MinBound) != (newOptions & JsonNumberOptions.MinBound))
			{
				if ((newOptions & JsonNumberOptions.MinBound) != 0)
					minProperty.longValue = (newOptions & JsonNumberOptions.WholeNumber) != 0
						? long.MinValue
						: -0x7FEFFFFFFFFFFFFF; // Hex of double.MinValue
				else
					minProperty.longValue = 0;
			}

			if ((oldOptions & JsonNumberOptions.MaxBound) != (newOptions & JsonNumberOptions.MaxBound))
			{
				if ((newOptions & JsonNumberOptions.MaxBound) != 0)
					maxProperty.longValue = (newOptions & JsonNumberOptions.WholeNumber) != 0
						? long.MaxValue
						: 0x7FEFFFFFFFFFFFFF; // Hex of double.MaxValue
				else
					maxProperty.longValue = 0;
			}
		}
	}
}