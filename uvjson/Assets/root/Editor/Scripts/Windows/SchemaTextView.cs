using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema.Windows
{
	/// <summary>The coloured text of a schema, of any length: Unity draws only the first 16,383 characters of a text.</summary>
	/// <remarks>
	/// Made once per text. Only the blocks of lines in view are drawn: since Unity 6 every text that is drawn allocates, so a text per line
	/// would cost more.
	/// </remarks>
	internal sealed class SchemaTextView
	{
		private const float Margin = 4f;
		private const int MaxBlockLength = 6000;
		private const int MaxBlockLines = 60;

		// The colours are made for a dark background, also in the light theme
		private static readonly Color BackgroundColor = new(0.16f, 0.16f, 0.16f);
		private static readonly Color TextColor = new(0.8f, 0.8f, 0.8f);

		private readonly List<Block> _blocks = new();
		private GUIStyle _style;
		private Vector2 _size;
		private Vector2 _scrollPosition;
		private bool _isMeasured;

		private struct Block
		{
			public GUIContent Content;
			public float Position;
			public float Height;
		}

		public void SetText(string text)
		{
			_blocks.Clear();
			_isMeasured = false;
			_scrollPosition = Vector2.zero;

			var colored = SchemaTextHighlighter.Highlight(text.TrimEnd('\n').Replace("\t", "    "));

			for (var start = 0; start < colored.Length;)
			{
				var end = FindBlockEnd(colored, start);
				_blocks.Add(new Block { Content = new GUIContent(colored.Substring(start, end - start)) });

				// Without the line end between two blocks
				start = end + 1;
			}
		}

		public void Draw(Rect rect)
		{
			// Styles exist only while a window draws
			if (_style == null)
			{
				_style = new GUIStyle(EditorStyles.label) { wordWrap = false, richText = true, padding = new RectOffset(), margin = new RectOffset() };
				_style.normal.textColor = TextColor;
			}

			if (_isMeasured == false)
				Measure();

			EditorGUI.DrawRect(rect, BackgroundColor);

			_scrollPosition = GUI.BeginScrollView(rect, _scrollPosition, new Rect(0f, 0f, _size.x + 2f * Margin, _size.y + 2f * Margin));

			if (Event.current.type == EventType.Repaint)
				DrawBlocks(_scrollPosition.y - Margin, _scrollPosition.y - Margin + rect.height);

			GUI.EndScrollView();
		}

		private static int FindBlockEnd(string text, int start)
		{
			var end = start;

			for (var line = 0; line < MaxBlockLines; line++)
			{
				var next = text.IndexOf('\n', line == 0 ? start : end + 1);

				if (next < 0)
					next = text.Length;

				if (line > 0 && next - start > MaxBlockLength)
					break;

				end = next;

				if (end == text.Length)
					break;
			}

			return end;
		}

		private void DrawBlocks(float top, float bottom)
		{
			foreach (var block in _blocks)
			{
				if (block.Position + block.Height > top && block.Position < bottom)
					_style.Draw(new Rect(Margin, Margin + block.Position, _size.x, block.Height), block.Content, false, false, false, false);
			}
		}

		private void Measure()
		{
			_size = Vector2.zero;

			for (var i = 0; i < _blocks.Count; i++)
			{
				var block = _blocks[i];
				var size = _style.CalcSize(block.Content);

				block.Position = _size.y;
				block.Height = size.y;
				_blocks[i] = block;
				_size = new Vector2(math.max(_size.x, size.x), _size.y + size.y);
			}

			_isMeasured = true;
		}
	}
}
