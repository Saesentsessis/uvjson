using System;
using System.Linq;
using Saesentsessis.Json.Schema;
using Unity.Collections.LowLevel.Unsafe;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema.Inspectors
{
	/// <summary>How large an asset is, for its Inspector: the whole size, and what it consists of when unfolded.</summary>
	internal class SizeBreakdown
	{
		private const float SizeWidth = 72f;
		private const float ShareWidth = 40f;
		private const float IndentWidth = 15f;

		private static readonly GUIContent Title = new("Size");

		// Built when the parts are set, not on every event. A string instead would be a new text to Unity 6 each time
		private Part[] _parts = Array.Empty<Part>();
		private GUIContent _total = GUIContent.none;
		private bool _isUnfolded;

		private struct Part
		{
			public GUIContent Name;
			public GUIContent Size;
			public GUIContent Share;
			public GUIContent Detail;
		}

		/// <param name="headerSize">Bytes of an asset file that aren't part of the schema in memory.</param>
		public void SetSchema(in NativeJsonSchema schema, int headerSize = 0)
		{
			SetParts(
				Items("Nodes", schema.Nodes.Length, UnsafeUtility.SizeOf<RuntimeJsonSchemaNode>()),
				Items("Properties", schema.Properties.Length, UnsafeUtility.SizeOf<RuntimeJsonSchemaProperty>()),
				("Property names", schema.Keys.Length, "UTF-8 text"),
				("Header", headerSize, string.Empty));
		}

		/// <summary>Parts without any bytes are left out.</summary>
		public void SetParts(params (string Name, long Bytes, string Detail)[] parts)
		{
			var total = parts.Sum(part => part.Bytes);

			_total = new GUIContent(Format(total));
			_parts = parts.Where(part => part.Bytes > 0).Select(part => new Part
			{
				Name = new GUIContent(part.Name),
				Size = new GUIContent(Format(part.Bytes)),
				Share = new GUIContent($"{100.0 * part.Bytes / total:0}%"),
				Detail = new GUIContent(part.Detail)
			}).ToArray();
		}

		public static (string Name, long Bytes, string Detail) Items(string name, int count, int size)
		{
			return (name, (long)count * size, $"{count:N0} \u00d7 {size} bytes");
		}

		/// <summary>Of what <see cref="Draw(Rect)"/> draws: one line, and one for each part when unfolded.</summary>
		public float Height => (_isUnfolded ? _parts.Length + 1 : 1) * LineHeight - EditorGUIUtility.standardVerticalSpacing;

		private static float LineHeight => EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;

		public void Draw() => Draw(EditorGUILayout.GetControlRect(false, Height));

		public void Draw(Rect area)
		{
			var rect = new Rect(area.x, area.y, area.width, EditorGUIUtility.singleLineHeight);
			var isUnfolded = _isUnfolded;

			_isUnfolded = EditorGUI.Foldout(rect, _isUnfolded, Title, true);
			GUI.Label(ValueRect(rect), _total, EditorStyles.boldLabel);

			// The area was measured before a click could unfold it
			if (isUnfolded == false)
				return;

			foreach (var part in _parts)
			{
				rect.y += LineHeight;

				GUI.Label(new Rect(rect.x + IndentWidth, rect.y, rect.width - IndentWidth, rect.height), part.Name, EditorStyles.label);

				var value = ValueRect(rect);
				GUI.Label(new Rect(value.x, value.y, SizeWidth, value.height), part.Size, EditorStyles.label);
				GUI.Label(new Rect(value.x + SizeWidth, value.y, ShareWidth, value.height), part.Share, EditorStyles.miniLabel);
				value.xMin += SizeWidth + ShareWidth;
				GUI.Label(value, part.Detail, EditorStyles.miniLabel);
			}
		}

		private static Rect ValueRect(Rect row)
		{
			row.xMin += EditorGUIUtility.labelWidth;
			return row;
		}

		private static string Format(long bytes) => bytes < 1024 ? $"{bytes} bytes" : EditorUtility.FormatBytes(bytes);
	}
}
