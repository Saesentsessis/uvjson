using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>Draws a part of an Editor window, sends it input, and counts what it allocates.</summary>
	internal class WindowHost : EditorWindow
	{
		private Action<Rect> _draw;
		private Exception _exception;
		private Recorder _recorder;

		public static WindowHost Open(Action<Rect> draw, Vector2 size)
		{
			var window = CreateInstance<WindowHost>();
			window._draw = draw;
			window.position = new Rect(new Vector2(50f, 50f), size);
			window.ShowPopup();
			window.Focus();

			return window;
		}

		/// <summary>A layout and a repaint event. Throws what the drawing threw.</summary>
		public void Redraw()
		{
			// Internal to Unity
			typeof(EditorWindow).GetMethod("RepaintImmediately", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(this, null);
			ThrowCaught();
		}

		public int RedrawAndCountAllocations()
		{
			_recorder = Recorder.Get("GC.Alloc");
			_recorder.FilterToCurrentThread();
			_recorder.enabled = false;

			// Starts at zero
			_ = _recorder.sampleBlockCount;

			try
			{
				Redraw();
				return _recorder.sampleBlockCount;
			}
			finally
			{
				_recorder.CollectFromAllThreads();
				_recorder = null;
			}
		}

		public void Click(Vector2 point)
		{
			Send(new Event { type = EventType.MouseDown, mousePosition = point, button = 0, clickCount = 1 });
			Send(new Event { type = EventType.MouseUp, mousePosition = point, button = 0, clickCount = 1 });
			Redraw();
		}

		public void Scroll(Vector2 point, float lines)
		{
			Send(new Event { type = EventType.ScrollWheel, mousePosition = point, delta = new Vector2(0f, lines) });
		}

		public void Press(KeyCode key)
		{
			Send(new Event { type = EventType.KeyDown, keyCode = key });
			Redraw();
		}

		private void OnGUI()
		{
			if (_recorder != null)
				_recorder.enabled = true;

			try
			{
				_draw(new Rect(0f, 0f, position.width, position.height));
			}
			catch (Exception exception) when (exception is not ExitGUIException)
			{
				_exception ??= exception;
			}

			if (_recorder != null)
				_recorder.enabled = false;
		}

		private void Send(Event current)
		{
			SendEvent(current);
			ThrowCaught();
		}

		private void ThrowCaught()
		{
			if (_exception != null)
				throw new InvalidOperationException("Drawing threw an exception.", _exception);
		}
	}
}
