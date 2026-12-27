using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using Saesentsessis.Json.Schema.Authoring;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Saesentsessis.Editor.Json.Schema.Authoring
{
	/// <summary>Draws a field with <see cref="SubclassPickerAttribute"/>: a menu of classes, and below it the fields of the picked one.</summary>
	/// <remarks>
	/// A class with a property drawer of its own is drawn by that, if it has an <c>OnGUI</c>. The texts are made once per class, so
	/// redrawing doesn't build them again.
	/// </remarks>
	[CustomPropertyDrawer(typeof(SubclassPickerAttribute))]
	internal sealed class SubclassPickerDrawer : PropertyDrawer
	{
		private const float LabelGap = 2f;
		private const string WrongField = "[SubclassPicker] needs [SerializeReference] on the same field.";

		// A domain reload clears them, and only a domain reload brings new classes
		private static readonly Dictionary<Type, SubclassCandidate[]> CandidatesByBaseType = new();
		private static readonly Dictionary<Type, GUIContent> ContentByType = new();
		// By property path: a menu that is opened again still has its search text
		private static readonly Dictionary<string, AdvancedDropdownState> DropdownStates = new();
		private static readonly GUIContent NullContent = new(SubclassDropdown.NullDisplayName, "Nothing is picked. Click to pick a class.");
		private static readonly GUIContent MixedContent = new("\u2014", "The selected objects have different values.");

		private static readonly Func<SerializedProperty, bool> HasOwnDrawer = BindHasOwnDrawer();

		/// <summary>The classes for a field of this type, sorted. The array is cached: don't change it.</summary>
		internal static SubclassCandidate[] GetCandidates(Type baseType)
		{
			if (CandidatesByBaseType.TryGetValue(baseType, out SubclassCandidate[] cached))
				return cached;

			var candidates = new List<SubclassCandidate>();

			if (IsSelectable(baseType))
				candidates.Add(new SubclassCandidate(baseType));

			foreach (Type type in TypeCache.GetTypesDerivedFrom(baseType))
			{
				if (IsSelectable(type))
					candidates.Add(new SubclassCandidate(type));
			}

			candidates.Sort(static (left, right) => string.CompareOrdinal(left.SortKey, right.SortKey));

			cached = candidates.ToArray();
			CandidatesByBaseType.Add(baseType, cached);

			return cached;
		}

		/// <summary>Whether Unity can store an object of the class in a <c>[SerializeReference]</c> field, and the picker can create one.</summary>
		internal static bool IsSelectable(Type type) =>
			type.IsClass && type.IsAbstract == false && type.IsGenericType == false &&
			// Unity drops others without a word
			type.IsDefined(typeof(SerializableAttribute), false) &&
			// These belong in an ordinary object field
			typeof(Object).IsAssignableFrom(type) == false &&
			type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null) != null;

		/// <summary>The declared type of the field, or of the elements of an array or list. Null if it can't be found.</summary>
		internal static Type FieldTypeOf(SerializedProperty property)
		{
			// "Assembly Namespace.Outer/Nested"
			string name = property.managedReferenceFieldTypename;
			int space = name.IndexOf(' ');

			return space < 0 ? null : Type.GetType($"{name.Substring(space + 1).Replace('/', '+')}, {name.Substring(0, space)}");
		}

		/// <summary>Gives each object a new instance of the class, or null. Can be undone.</summary>
		internal static void Pick(Object[] targets, string propertyPath, Type type)
		{
			foreach (Object target in targets)
			{
				// Deleted while the menu was open
				if (target == null)
					continue;

				using var serializedObject = new SerializedObject(target);
				SerializedProperty property = serializedObject.FindProperty(propertyPath);

				if (property == null)
					continue;

				property.managedReferenceValue = type == null ? null : Activator.CreateInstance(type, true);
				// Otherwise it looks as if nothing had happened
				property.isExpanded = type != null;
				serializedObject.ApplyModifiedProperties();
			}
		}

		/// <summary>
		/// Gives the property a copy of its object if the same field of an earlier array or list element has the same object.
		/// </summary>
		/// <remarks>
		/// Unity copies the reference when it copies an element: for "Duplicate Array Element", and for "+" on a list of structs or
		/// classes with such a field. An edit of one element would change both. Compares with the elements before it at one level of
		/// nested lists at a time, to stay cheap: elements that were added while folded, and then copied with their parent, can still share.
		/// </remarks>
		internal static void Unshare(SerializedProperty property)
		{
			object value = property.managedReferenceValue;

			if (value != null && property.serializedObject.isEditingMultipleObjects == false && IsShared(property))
				property.managedReferenceValue = CopyOf(value);
		}

		/// <summary>A copy of everything that Unity serializes, with nested references.</summary>
		/// <remarks>EditorJsonUtility would lose references to objects that aren't saved.</remarks>
		internal static object CopyOf(object value) => JsonUtility.FromJson(JsonUtility.ToJson(value), value.GetType());

		// Whether an object around the field is the same in both elements, as in a list without a picker. Then there is only one field:
		// a copy would land in both elements, and be made again on every redraw. The paths are the same for the last `common` characters
		private static bool IsInSharedObject(SerializedObject target, string path, string otherPath, int common)
		{
			for (int dot = path.IndexOf('.', path.Length - common); dot >= 0; dot = path.IndexOf('.', dot + 1))
			{
				using SerializedProperty around = target.FindProperty(path.Substring(0, dot));

				if (around == null || around.propertyType != SerializedPropertyType.ManagedReference)
					continue;

				using SerializedProperty other = target.FindProperty(otherPath.Substring(0, dot + otherPath.Length - path.Length));

				if (other != null && other.propertyType == SerializedPropertyType.ManagedReference
					&& other.managedReferenceId == around.managedReferenceId)
					return true;
			}

			return false;
		}

		// "items.Array.data[2].value" is compared with "items.Array.data[0].value" and "items.Array.data[1].value"
		private static bool IsShared(SerializedProperty property)
		{
			const string element = "data[";
			string path = property.propertyPath;
			long id = property.managedReferenceId;

			for (int start = path.IndexOf(element, StringComparison.Ordinal); start >= 0; start = path.IndexOf(element, start + 1, StringComparison.Ordinal))
			{
				int number = start + element.Length;
				int end = path.IndexOf(']', number);
				int index = int.Parse(path.Substring(number, end - number));

				for (int i = 0; i < index; i++)
				{
					string otherPath = $"{path.Substring(0, number)}{i}{path.Substring(end)}";
					using SerializedProperty other = property.serializedObject.FindProperty(otherPath);

					// An element with an object of another class can lack the field
					if (other != null && other.propertyType == SerializedPropertyType.ManagedReference && other.managedReferenceId == id
						&& IsInSharedObject(property.serializedObject, path, otherPath, path.Length - end) == false)
						return true;
				}
			}

			return false;
		}

		private static GUIContent ContentOf(SerializedProperty property)
		{
			if (property.hasMultipleDifferentValues)
				return MixedContent;

			// The type name that Unity has for it is a new string every time
			object value = property.managedReferenceValue;

			if (value == null)
				return NullContent;

			Type type = value.GetType();

			if (ContentByType.TryGetValue(type, out GUIContent content) == false)
			{
				content = new GUIContent(ObjectNames.NicifyVariableName(type.Name), type.FullName);
				ContentByType.Add(type, content);
			}

			return content;
		}

		// Whether Unity has another drawer for the property after this one: the one of the picked class. Only Unity's internals tell
		private static Func<SerializedProperty, bool> BindHasOwnDrawer()
		{
			const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
			Assembly editor = typeof(EditorGUI).Assembly;
			MethodInfo getHandler = editor.GetType("UnityEditor.ScriptAttributeUtility")?.GetMethod("GetHandler", flags, null, new[] { typeof(SerializedProperty) }, null);
			PropertyInfo hasDrawer = getHandler?.ReturnType.GetProperty("hasPropertyDrawer", flags);

			// Without them, every class is drawn field by field
			if (hasDrawer == null)
				return static _ => false;

			ParameterExpression property = Expression.Parameter(typeof(SerializedProperty));
			return Expression.Lambda<Func<SerializedProperty, bool>>(Expression.Property(Expression.Call(getHandler, property), hasDrawer), property).Compile();
		}

		// Objects with different classes have no fields in common that could be drawn
		private static bool HasFields(SerializedProperty property) => property.hasVisibleChildren && property.hasMultipleDifferentValues == false;

		private static void ShowDropdown(Rect button, SerializedProperty property)
		{
			Type baseType = FieldTypeOf(property);
			string path = property.propertyPath;

			if (baseType == null)
			{
				Debug.LogError($"[SubclassPicker] can't find the type '{property.managedReferenceFieldTypename}' of '{path}'.");
				return;
			}

			if (DropdownStates.TryGetValue(path, out AdvancedDropdownState state) == false)
			{
				state = new AdvancedDropdownState();
				DropdownStates.Add(path, state);
			}

			// By the time something is picked, the Inspector can have disposed the property and its SerializedObject
			Object[] targets = property.serializedObject.targetObjects;
			var dropdown = new SubclassDropdown(state, baseType, GetCandidates(baseType), type => Pick(targets, path, type));
			dropdown.Show(button);
		}

		private static void DrawFields(Rect position, float y, SerializedProperty property, GUIContent label)
		{
			if (HasOwnDrawer(property))
			{
				y += EditorGUIUtility.standardVerticalSpacing;
				EditorGUI.indentLevel++;
				// Unity knows that this drawer is at work, and takes the next one
				EditorGUI.PropertyField(new Rect(position.x, y, position.width, EditorGUI.GetPropertyHeight(property, label, true)), property, label, true);
				EditorGUI.indentLevel--;
				return;
			}

			// One by one: drawing the property itself could lead back to this drawer, without end
			SerializedProperty field = property.Copy();
			SerializedProperty end = property.GetEndProperty();
			EditorGUI.indentLevel++;

			for (bool enter = true; field.NextVisible(enter) && SerializedProperty.EqualContents(field, end) == false; enter = false)
			{
				y += EditorGUIUtility.standardVerticalSpacing;

				float height = EditorGUI.GetPropertyHeight(field, true);
				EditorGUI.PropertyField(new Rect(position.x, y, position.width, height), field, true);
				y += height;
			}

			EditorGUI.indentLevel--;
		}

		private static void DrawPicker(Rect button, SerializedProperty property)
		{
			// The rect is final: the indentation of nested fields must not move it again
			int indent = EditorGUI.indentLevel;
			EditorGUI.indentLevel = 0;
			bool isClicked = EditorGUI.DropdownButton(button, ContentOf(property), FocusType.Keyboard);
			EditorGUI.indentLevel = indent;

			if (isClicked)
				ShowDropdown(button, property);
		}

		public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
		{
			if (property.propertyType != SerializedPropertyType.ManagedReference)
				return EditorGUIUtility.singleLineHeight * 2f;

			float height = EditorGUIUtility.singleLineHeight;

			if (property.isExpanded == false || HasFields(property) == false)
				return height;

			if (HasOwnDrawer(property))
				return height + EditorGUIUtility.standardVerticalSpacing + EditorGUI.GetPropertyHeight(property, label, true);

			SerializedProperty field = property.Copy();
			SerializedProperty end = property.GetEndProperty();

			for (bool enter = true; field.NextVisible(enter) && SerializedProperty.EqualContents(field, end) == false; enter = false)
				height += EditorGUIUtility.standardVerticalSpacing + EditorGUI.GetPropertyHeight(field, true);

			return height;
		}

		public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
		{
			if (property.propertyType != SerializedPropertyType.ManagedReference)
			{
				EditorGUI.HelpBox(position, WrongField, MessageType.Error);
				return;
			}

			// Before the event can edit anything, and not while drawing, because it allocates
			if (GUI.enabled && Event.current.type is not (EventType.Layout or EventType.Repaint))
				Unshare(property);

			var row = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
			var button = row;
			button.xMin = Math.Min(row.x + EditorGUIUtility.labelWidth + LabelGap, row.xMax);

			var name = row;
			name.xMax = button.xMin;

			label = EditorGUI.BeginProperty(position, label, property);
			bool hasFields = HasFields(property);

			if (hasFields)
				property.isExpanded = EditorGUI.Foldout(name, property.isExpanded, label, true);
			else
				EditorGUI.LabelField(name, label);

			DrawPicker(button, property);

			if (hasFields && property.isExpanded)
				DrawFields(position, row.yMax, property, label);

			EditorGUI.EndProperty();
		}
	}
}
