using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Tests.Editor.Json.Schema.Authoring
{
	/// <summary>Draws an Inspector outside of the Editor's own windows. Works in batch mode, with a graphics device.</summary>
	internal class InspectorWindow : EditorWindow
	{
		private UnityEditor.Editor _editor;
		private Exception _exception;

		public static InspectorWindow Open(UnityEngine.Object target)
		{
			var window = CreateInstance<InspectorWindow>();
			window._editor = UnityEditor.Editor.CreateEditor(target);
			window.position = new Rect(50, 50, 480, 640);
			window.ShowPopup();
			window.Focus();

			return window;
		}

		public UnityEditor.Editor Inspector => _editor;

		/// <summary>A layout and a repaint event. Throws what the Inspector threw.</summary>
		public void Redraw()
		{
			typeof(EditorWindow).GetMethod("RepaintImmediately", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(this, null);
			ThrowCaught();
		}

		public void Send(Event current)
		{
			SendEvent(current);
			ThrowCaught();
		}

		private void OnGUI()
		{
			try
			{
				// As in the Inspector: what an importer made can't be edited
				using (new EditorGUI.DisabledScope(EditorUtility.IsPersistent(_editor.target)))
					_editor.OnInspectorGUI();
			}
			catch (Exception exception) when (exception is not ExitGUIException)
			{
				_exception ??= exception;
			}
		}

		private void OnDestroy()
		{
			DestroyImmediate(_editor);
		}

		private void ThrowCaught()
		{
			if (_exception != null)
				throw new InvalidOperationException("The Inspector threw an exception.", _exception);
		}
	}
}
