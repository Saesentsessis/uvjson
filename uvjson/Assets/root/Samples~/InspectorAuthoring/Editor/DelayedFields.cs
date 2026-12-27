using System.Globalization;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema.Authoring
{
	/// <summary>Fields that apply their value on Enter or when they lose the focus, for types Unity has none for.</summary>
	internal static class DelayedFields
	{
		/// <summary>Anything that isn't a whole number in the range leaves the value as it was.</summary>
		public static void Integer(Rect rect, SerializedProperty property, long lowest = long.MinValue, long highest = long.MaxValue)
		{
			var label = EditorGUI.BeginProperty(rect, new GUIContent(property.displayName, property.tooltip), property);

			EditorGUI.BeginChangeCheck();
			var text = EditorGUI.DelayedTextField(rect, label, property.longValue.ToString(CultureInfo.InvariantCulture));

			if (EditorGUI.EndChangeCheck() &&
			    long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) &&
			    value >= lowest && value <= highest)
				property.longValue = value;

			EditorGUI.EndProperty();
		}

		/// <summary>The same for a <c>long</c> that holds the bits of a <c>ulong</c>.</summary>
		public static void UnsignedInteger(Rect rect, SerializedProperty property)
		{
			var label = EditorGUI.BeginProperty(rect, new GUIContent(property.displayName, property.tooltip), property);

			EditorGUI.BeginChangeCheck();
			var text = EditorGUI.DelayedTextField(rect, label, unchecked((ulong)property.longValue).ToString(CultureInfo.InvariantCulture));

			if (EditorGUI.EndChangeCheck() && ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
				property.longValue = unchecked((long)value);

			EditorGUI.EndProperty();
		}
	}
}
