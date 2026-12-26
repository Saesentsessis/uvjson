using System;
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
				var newMin = EditorGUI.DelayedDoubleField(rect, "Min", UnsafeUtility.As<long, double>(ref min));
				if (EditorGUI.EndChangeCheck())
					minProperty.longValue = UnsafeUtility.As<double, long>(ref newMin);
			}
			else
				DelayedFields.Integer(rect, minProperty);
			
			EditorGUI.EndDisabledGroup();
			
			rect.y += FieldHeight;
			
			EditorGUI.BeginDisabledGroup((options & JsonNumberOptions.MaxBound) == 0);

			if ((options & JsonNumberOptions.WholeNumber) == 0)
			{
				var max = maxProperty.longValue;
				
				EditorGUI.BeginChangeCheck();
				var newMax = EditorGUI.DelayedDoubleField(rect, "Max", UnsafeUtility.As<long, double>(ref max));
				if (EditorGUI.EndChangeCheck())
					maxProperty.longValue = UnsafeUtility.As<double, long>(ref newMax);
			}
			else
				DelayedFields.Integer(rect, maxProperty);
			
			EditorGUI.EndDisabledGroup();

			rect.y += FieldHeight;

			EditorGUI.PropertyField(rect, property.FindPropertyRelative("nullable"), NullableLabel);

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
						: BitConverter.DoubleToInt64Bits(double.MinValue);
				else
					minProperty.longValue = 0;

				if ((newOptions & JsonNumberOptions.MaxBound) != 0)
					maxProperty.longValue = (newOptions & JsonNumberOptions.WholeNumber) != 0
						? long.MaxValue
						: BitConverter.DoubleToInt64Bits(double.MaxValue);
				else
					maxProperty.longValue = 0;

				return;
			}
			
			if ((oldOptions & JsonNumberOptions.MinBound) != (newOptions & JsonNumberOptions.MinBound))
			{
				if ((newOptions & JsonNumberOptions.MinBound) != 0)
					minProperty.longValue = (newOptions & JsonNumberOptions.WholeNumber) != 0
						? long.MinValue
						: BitConverter.DoubleToInt64Bits(double.MinValue);
				else
					minProperty.longValue = 0;
			}

			if ((oldOptions & JsonNumberOptions.MaxBound) != (newOptions & JsonNumberOptions.MaxBound))
			{
				if ((newOptions & JsonNumberOptions.MaxBound) != 0)
					maxProperty.longValue = (newOptions & JsonNumberOptions.WholeNumber) != 0
						? long.MaxValue
						: BitConverter.DoubleToInt64Bits(double.MaxValue);
				else
					maxProperty.longValue = 0;
			}
		}
	}
}