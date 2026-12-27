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
		private static readonly GUIContent UnsignedLabel = new GUIContent("Unsigned",
			"From 0 to 18446744073709551615, as a ulong, instead of the numbers that a long can hold.");

		private static readonly GUIContent NullableLabel = new GUIContent("Nullable", "Null is accepted too: #nullable in a .uvjsonschema.");
		
		public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
		{
			// The options, the minimum, the maximum, for whole numbers whether it is unsigned, and whether it is nullable
			var isWhole = (property.FindPropertyRelative("options").intValue & (int)JsonNumberOptions.WholeNumber) != 0;

			return (isWhole ? 5 : 4) * FieldHeight - EditorGUIUtility.standardVerticalSpacing;
		}

		public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
		{
			EditorGUI.BeginProperty(position, label, property);
			
			var rect = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);

			var optionsProperty = property.FindPropertyRelative("options");
			var minProperty = property.FindPropertyRelative("min");
			var maxProperty = property.FindPropertyRelative("max");
			var unsignedProperty = property.FindPropertyRelative("unsigned");

			var options = (JsonNumberOptions)optionsProperty.intValue;
			
			EditorGUI.BeginChangeCheck();
			EditorGUI.PropertyField(rect, optionsProperty);
			if (EditorGUI.EndChangeCheck())
				UpdateRangeValues(optionsProperty, options, minProperty, maxProperty, unsignedProperty.boolValue);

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
				DrawWhole(rect, minProperty, unsignedProperty.boolValue);
			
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
				DrawWhole(rect, maxProperty, unsignedProperty.boolValue);
			
			EditorGUI.EndDisabledGroup();

			rect.y += FieldHeight;

			if ((options & JsonNumberOptions.WholeNumber) != 0)
			{
				EditorGUI.BeginChangeCheck();
				EditorGUI.PropertyField(rect, unsignedProperty, UnsignedLabel);
				if (EditorGUI.EndChangeCheck())
					UpdateUnsigned(options, minProperty, maxProperty, unsignedProperty.boolValue);

				rect.y += FieldHeight;
			}

			EditorGUI.PropertyField(rect, property.FindPropertyRelative("nullable"), NullableLabel);

			EditorGUI.EndProperty();
		}

		private static void DrawWhole(Rect rect, SerializedProperty property, bool isUnsigned)
		{
			if (isUnsigned)
				DelayedFields.UnsignedInteger(rect, property);
			else
				DelayedFields.Integer(rect, property);
		}

		// A limit that was just ticked, or belonged to the other type, excludes nothing
		private static void UpdateRangeValues(SerializedProperty optionsProperty, JsonNumberOptions oldOptions,
			SerializedProperty minProperty, SerializedProperty maxProperty, bool isUnsigned)
		{
			var newOptions = (JsonNumberOptions)optionsProperty.intValue;
			var changed = oldOptions ^ newOptions;
			var isOtherType = (changed & JsonNumberOptions.WholeNumber) != 0;

			if (isOtherType || (changed & JsonNumberOptions.MinBound) != 0)
				minProperty.longValue = (newOptions & JsonNumberOptions.MinBound) != 0 ? LowestOf(newOptions, isUnsigned) : 0;

			if (isOtherType || (changed & JsonNumberOptions.MaxBound) != 0)
				maxProperty.longValue = (newOptions & JsonNumberOptions.MaxBound) != 0 ? HighestOf(newOptions, isUnsigned) : 0;
		}

		// The same bits mean something else now: keeps the limits that both types have
		private static void UpdateUnsigned(JsonNumberOptions options, SerializedProperty minProperty, SerializedProperty maxProperty,
			bool isUnsigned)
		{
			if ((options & JsonNumberOptions.MinBound) != 0 && minProperty.longValue < 0)
				minProperty.longValue = isUnsigned ? 0 : long.MaxValue;

			if ((options & JsonNumberOptions.MaxBound) != 0 &&
			    (maxProperty.longValue < 0 || (isUnsigned && maxProperty.longValue == long.MaxValue)))
				maxProperty.longValue = HighestOf(options, isUnsigned);
		}

		private static long LowestOf(JsonNumberOptions options, bool isUnsigned)
		{
			if ((options & JsonNumberOptions.WholeNumber) == 0)
				return BitConverter.DoubleToInt64Bits(double.MinValue);

			return isUnsigned ? 0 : long.MinValue;
		}

		private static long HighestOf(JsonNumberOptions options, bool isUnsigned)
		{
			if ((options & JsonNumberOptions.WholeNumber) == 0)
				return BitConverter.DoubleToInt64Bits(double.MaxValue);

			return isUnsigned ? unchecked((long)ulong.MaxValue) : long.MaxValue;
		}
	}
}
