using System;
using System.Collections.Generic;
using System.IO;
using Saesentsessis.Editor.Json.Schema.CSharp;
using Saesentsessis.Editor.Json.Schema.Inspectors;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema.Windows
{
	/// <summary>The schemas that are made from C# types: every marked type with its text or errors, and a button to save one as a file.</summary>
	/// <remarks>Texts are made when the data changes, not while drawing. Nothing is laid out automatically, which would allocate.</remarks>
	internal sealed class JsonSchemasWindow : EditorWindow
	{
		private const string MenuPath = "Window/Saesentsessis/uvjson/Schemas from C#";
		private const string Extension = "uvjsonschema";

		private const float Spacing = 4f;
		private const float ButtonWidth = 72f;
		private const float IconSize = 16f;

		private static readonly Color LineColor = new(0f, 0f, 0f, 0.4f);

		private static readonly GUIContent CopyContent = new("Copy", "Copies the schema or the errors");
		private static readonly GUIContent SaveContent = new("Save As...",
			"Saves the schema as a .uvjsonschema file in the project. The file is a copy and doesn't follow the class.");
		private static readonly GUIContent EmptyContent = new(
			"No type is marked.\n\nPut [JsonSchema] on a class or struct that you read with JsonUtility, or " +
			"[assembly: JsonSchema(typeof(Document<ShopConfig>))] in any file for a closed generic type.");

		// By name, so that it stays the same after scripts have reloaded
		[SerializeField] private string selectedType;

		// Unity would bring these back after scripts have reloaded, when the types may be others
		[NonSerialized] private Row[] _rows;
		[NonSerialized] private GUIContent _summary;
		[NonSerialized] private Texture _errorIcon;
		[NonSerialized] private bool _hasErrors;
		[NonSerialized] private int _selected;
		[NonSerialized] private Vector2 _listPosition;
		[NonSerialized] private bool _isSelectionInView;

		// The selected type
		[NonSerialized] private string _text;
		[NonSerialized] private GUIContent _error;
		[NonSerialized] private float _errorWidth;
		[NonSerialized] private float _errorHeight;
		[NonSerialized] private Vector2 _errorPosition;

		private readonly SizeBreakdown _size = new();
		private readonly SchemaTextView _textView = new();

		[NonSerialized] private GUIStyle _selectionStyle;
		[NonSerialized] private GUIStyle _rowStyle;
		[NonSerialized] private GUIStyle _titleStyle;
		[NonSerialized] private GUIStyle _messageStyle;

		private struct Row
		{
			public Type Type;
			public GUIContent Name;
			public bool HasError;
		}

		[MenuItem(MenuPath)]
		private static void Open()
		{
			var window = GetWindow<JsonSchemasWindow>("C# Schemas");
			window.minSize = new Vector2(420f, 200f);
		}

		/// <summary>Writes the schema of a type to a file in the project and imports it.</summary>
		/// <param name="path">Relative to the project folder. A file that exists is replaced, and references to it stay.</param>
		internal static void Save(string text, string path)
		{
			File.WriteAllText(path, text);
			AssetDatabase.ImportAsset(path);
		}

		private static Rect Inset(Rect rect) => new(rect.x + Spacing, rect.y + Spacing, rect.width - 2f * Spacing, rect.height - 2f * Spacing);

		private static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

		private void OnGUI() => Draw(new Rect(0f, 0f, position.width, position.height));

		/// <summary>Lists these types instead of the marked ones.</summary>
		internal void SetTypes(List<Type> types)
		{
			_rows = new Row[types.Count];
			_selected = 0;

			var errorCount = 0;

			for (var i = 0; i < _rows.Length; i++)
			{
				var type = types[i];
				var hasError = GeneratedSchemas.Get(type).Error != null;

				if (hasError)
					errorCount++;

				_rows[i] = new Row
				{
					Type = type,
					Name = new GUIContent(JsonUtilityTypeReader.NameOf(type), type.ToString()),
					HasError = hasError
				};

				if (type.AssemblyQualifiedName == selectedType)
					_selected = i;
			}

			_hasErrors = errorCount > 0;
			_summary = new GUIContent(Count(_rows.Length, "type") + (_hasErrors ? $", {errorCount} with errors" : string.Empty));

			if (_rows.Length > 0)
				Select(_selected);
		}

		internal void Draw(Rect rect)
		{
			if (_rows == null)
				SetTypes(MarkedTypes.Find(null));

			MakeStyles();

			if (_rows.Length == 0)
			{
				GUI.Label(Inset(rect), EmptyContent, _messageStyle);
				return;
			}

			var listWidth = math.clamp(rect.width * 0.35f, 140f, 320f);

			SelectWithKeys();
			DrawList(new Rect(rect.x, rect.y, listWidth, rect.height));
			EditorGUI.DrawRect(new Rect(rect.x + listWidth, rect.y, 1f, rect.height), LineColor);
			DrawSelected(Inset(new Rect(rect.x + listWidth, rect.y, rect.width - listWidth, rect.height)));
		}

		private void MakeStyles()
		{
			if (_rowStyle != null)
				return;

			_errorIcon = EditorGUIUtility.IconContent("console.erroricon.sml").image;
			_selectionStyle = new GUIStyle("TV Selection");
			_rowStyle = new GUIStyle("TV Line") { alignment = TextAnchor.MiddleLeft, richText = false };
			_rowStyle.padding.left = 0;
			_titleStyle = new GUIStyle(EditorStyles.boldLabel) { clipping = TextClipping.Clip };
			_messageStyle = new GUIStyle(EditorStyles.label) { wordWrap = true, richText = false, alignment = TextAnchor.UpperLeft };
		}

		private void Select(int index)
		{
			_selected = index;
			selectedType = _rows[index].Type.AssemblyQualifiedName;

			var entry = GeneratedSchemas.Get(_rows[index].Type);

			if (entry.Error == null)
			{
				_text = entry.Text;
				_error = null;
				_textView.SetText(entry.Text);
				_size.SetSchema(in entry.Schema);
			}
			else
			{
				_text = null;
				_error = new GUIContent(entry.Error);
				_errorWidth = 0f;
				_errorPosition = Vector2.zero;
			}

			Repaint();
		}

		private void SelectWithKeys()
		{
			var current = Event.current;

			if (current.type != EventType.KeyDown || (current.keyCode != KeyCode.UpArrow && current.keyCode != KeyCode.DownArrow))
				return;

			var index = math.clamp(_selected + (current.keyCode == KeyCode.UpArrow ? -1 : 1), 0, _rows.Length - 1);

			if (index != _selected)
				Select(index);

			// The list shows as many rows as fit, so it may have to scroll
			_isSelectionInView = false;
			current.Use();
		}

		private void DrawList(Rect rect)
		{
			var rowHeight = EditorGUIUtility.singleLineHeight + 2f;

			GUI.Label(new Rect(rect.x + Spacing, rect.y + Spacing, rect.width - 2f * Spacing, rowHeight), _summary, EditorStyles.miniLabel);
			rect.yMin += rowHeight + Spacing;

			var contentHeight = _rows.Length * rowHeight;
			var width = rect.width - (contentHeight > rect.height ? GUI.skin.verticalScrollbar.fixedWidth : 0f);

			if (_isSelectionInView == false)
			{
				_listPosition.y = math.clamp(_listPosition.y, (_selected + 1) * rowHeight - rect.height, _selected * rowHeight);
				_isSelectionInView = true;
			}

			_listPosition = GUI.BeginScrollView(rect, _listPosition, new Rect(0f, 0f, width, contentHeight));

			var current = Event.current;
			var first = math.max((int)(_listPosition.y / rowHeight), 0);
			var end = math.min((int)((_listPosition.y + rect.height) / rowHeight) + 1, _rows.Length);

			for (var i = first; i < end; i++)
			{
				var row = new Rect(0f, i * rowHeight, width, rowHeight);

				if (current.type == EventType.Repaint)
					DrawRow(row, i);
				else if (current.type == EventType.MouseDown && current.button == 0 && row.Contains(current.mousePosition))
				{
					Select(i);
					current.Use();
				}
			}

			GUI.EndScrollView();
		}

		private void DrawRow(Rect rect, int index)
		{
			var isSelected = index == _selected;

			if (isSelected)
				_selectionStyle.Draw(rect, false, false, true, true);

			rect.xMin += Spacing;

			if (_rows[index].HasError)
				GUI.DrawTexture(new Rect(rect.x, rect.y + (rect.height - IconSize) / 2f, IconSize, IconSize), _errorIcon, ScaleMode.ScaleToFit);

			// All names start at the same place
			if (_hasErrors)
				rect.xMin += IconSize + Spacing;

			_rowStyle.Draw(rect, _rows[index].Name, false, false, isSelected, true);
		}

		private void DrawSelected(Rect rect)
		{
			var lineHeight = EditorGUIUtility.singleLineHeight;
			var save = new Rect(rect.xMax - ButtonWidth, rect.y, ButtonWidth, lineHeight);
			var copy = new Rect(save.x - ButtonWidth - Spacing, rect.y, ButtonWidth, lineHeight);

			GUI.Label(new Rect(rect.x, rect.y, copy.x - rect.x - Spacing, lineHeight), _rows[_selected].Name, _titleStyle);

			if (GUI.Button(copy, CopyContent))
				EditorGUIUtility.systemCopyBuffer = _text ?? _error.text;

			using (new EditorGUI.DisabledScope(_text == null))
			{
				if (GUI.Button(save, SaveContent))
					SaveSelected();
			}

			rect.yMin += lineHeight + Spacing;

			if (_error != null)
			{
				DrawError(rect);
				return;
			}

			var sizeHeight = _size.Height;
			_size.Draw(new Rect(rect.x, rect.y, rect.width, sizeHeight));
			rect.yMin += sizeHeight + Spacing;

			_textView.Draw(rect);
		}

		private void DrawError(Rect rect)
		{
			var width = rect.width - GUI.skin.verticalScrollbar.fixedWidth;

			if (_errorWidth != width)
			{
				_errorWidth = width;
				_errorHeight = _messageStyle.CalcHeight(_error, width);
			}

			_errorPosition = GUI.BeginScrollView(rect, _errorPosition, new Rect(0f, 0f, width, _errorHeight));
			EditorGUI.SelectableLabel(new Rect(0f, 0f, width, _errorHeight), _error.text, _messageStyle);
			GUI.EndScrollView();
		}

		private void SaveSelected()
		{
			var path = EditorUtility.SaveFilePanelInProject("Save schema", JsonSchemaTextWriter.IdentifierOf(_rows[_selected].Type), Extension,
				"The file is a copy: it doesn't change with the class.");

			// Empty after Cancel
			if (string.IsNullOrEmpty(path) == false)
			{
				Save(_text, path);
				EditorGUIUtility.PingObject(AssetDatabase.LoadMainAssetAtPath(path));
			}

			// The panel ran its own events, so this one is over
			GUIUtility.ExitGUI();
		}
	}
}
