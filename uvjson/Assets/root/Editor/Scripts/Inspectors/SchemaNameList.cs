using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema.Inspectors
{
	/// <summary>A list of names that folds, for an Inspector. Draws only the rows in view, so it can hold thousands.</summary>
	internal class SchemaNameList
	{
		private const int MaxVisibleRows = 20;
		private const float Margin = 3f;

		private readonly string _title;

		// Name and what is said about it
		private (string Name, string Description)[] _names = Array.Empty<(string, string)>();
		private GUIContent _header;
		private bool _isUnfolded;
		private Vector2 _scrollPosition;

		public SchemaNameList(string title)
		{
			_title = title;
			_header = new GUIContent(title);
		}

		public void SetNames(IEnumerable<(string Name, string Description)> names)
		{
			_names = names.OrderBy(name => name.Name, StringComparer.OrdinalIgnoreCase).ThenBy(name => name.Name, StringComparer.Ordinal).ToArray();
			_header = new GUIContent($"{_title} ({_names.Length})");
		}

		public void Draw()
		{
			if (_names.Length == 0)
			{
				EditorGUILayout.LabelField(_header);
				return;
			}

			_isUnfolded = EditorGUILayout.Foldout(_isUnfolded, _header, true);

			if (_isUnfolded == false)
				return;

			var rowHeight = EditorGUIUtility.singleLineHeight;
			var visibleRows = Mathf.Min(_names.Length, MaxVisibleRows);
			var background = EditorGUI.IndentedRect(EditorGUILayout.GetControlRect(false, visibleRows * rowHeight + 2f * Margin));
			var view = new Rect(background.x + Margin, background.y + Margin, background.width - 2f * Margin, background.height - 2f * Margin);
			var isScrolling = _names.Length > visibleRows;
			var content = new Rect(0f, 0f, view.width - (isScrolling ? GUI.skin.verticalScrollbar.fixedWidth : 0f), _names.Length * rowHeight);

			if (Event.current.type == EventType.Repaint)
				EditorStyles.textArea.Draw(background, false, false, false, false);

			_scrollPosition = GUI.BeginScrollView(view, _scrollPosition, content);

			var first = Mathf.Clamp((int)(_scrollPosition.y / rowHeight), 0, _names.Length - 1);
			var last = Mathf.Min(first + visibleRows, _names.Length - 1);

			for (var i = first; i <= last; i++)
			{
				var row = new Rect(12f, i * rowHeight, content.width - 12f, rowHeight);
				var name = new Rect(row.x, row.y, row.width * 0.65f, row.height);
				var description = new Rect(name.xMax, row.y, row.width - name.width, row.height);

				EditorGUI.SelectableLabel(name, _names[i].Name);
				EditorGUI.LabelField(description, _names[i].Description, EditorStyles.miniLabel);
			}

			GUI.EndScrollView();
		}
	}
}
