using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Random = System.Random;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// Random arrays of objects that mostly have the same keys as each other, for the comparison with earlier objects: nearly
	/// alike in every way, nested in one another, and now and then with a duplicate key.
	/// </summary>
	internal sealed class RepeatedObjects
	{
		// Prefixes of each other, and lengths around the 16 bytes compared and hashed at a time
		private static readonly string[] Keys =
		{
			"id", "i", "idx", "", "name", "names", "exactly8", "exactly15bytes_", "exactly16bytes__", "exactly17bytes___",
			"a key that is longer than two times sixteen bytes", "a key that is longer than two times sixteen bytez",
			"\u0416\u0438\u0437\u043D\u044C", "\u0416\u0438\u0437\u043D\u0456", "\"", "\\", "a\"", "a\\", "tab\t", "type", "value", "x", "y", "z"
		};

		private readonly Random _random;
		private readonly double _different;
		private readonly double _repeated;
		private readonly List<string[]> _shapes = new();
		private readonly StringBuilder _text = new();
		private readonly string _colon;
		private readonly string _comma;
		private int _duplicate = -1;

		private RepeatedObjects(Random random)
		{
			_random = random;
			_different = new[] { 0.0, 0.02, 0.3, 1.0 }[random.Next(4)];
			_repeated = random.Next(3) == 0 ? 0.02 : 0.0;
			_colon = random.Next(4) == 0 ? " : " : ":";
			_comma = random.Next(4) == 0 ? ",\n  " : ",";

			for (var count = random.Next(1, 5); count > 0; count--)
				_shapes.Add(Shape());
		}

		/// <param name="random">Source of everything about the document.</param>
		/// <param name="duplicate">Where the first duplicate key is, or -1.</param>
		public static string Document(Random random, out int duplicate)
		{
			var document = new RepeatedObjects(random);
			document.AppendObjects(random.Next(2, 40), 0);
			duplicate = document._duplicate;
			return document._text.ToString();
		}

		private string[] Shape()
		{
			var keys = Keys.OrderBy(_ => _random.Next()).Take(_random.Next(1, 14)).ToList();

			// More than are compared directly, and more than are remembered
			if (_random.Next(8) == 0)
				keys.AddRange(Enumerable.Range(0, _random.Next(3) == 0 ? 140 : 20).Select(i => "key" + i));

			// Several shapes that begin the same
			if (_shapes.Count > 0 && _random.Next(2) == 0)
				keys = _shapes[0].Take(_random.Next(1, _shapes[0].Length + 1)).Concat(keys).Distinct().ToList();

			return keys.ToArray();
		}

		private void AppendObjects(int count, int depth)
		{
			_text.Append('[');

			for (var i = 0; i < count; i++)
			{
				if (i > 0)
					_text.Append(_comma);

				AppendObject(depth);
			}

			_text.Append(']');
		}

		private void AppendObject(int depth)
		{
			var keys = _shapes[_random.Next(_shapes.Count)].ToList();

			if (_random.NextDouble() < _different)
				MakeDifferent(keys);

			var seen = new HashSet<string>();
			_text.Append('{');

			for (var i = 0; i < keys.Count; i++)
			{
				if (i > 0)
					_text.Append(_comma);

				var key = i > 0 && _random.NextDouble() < _repeated / 4 ? keys[_random.Next(i)] : keys[i];

				if (seen.Add(key) == false && _duplicate < 0)
					_duplicate = _text.Length;

				AppendKey(key);
				_text.Append(_colon);
				AppendValue(depth);
			}

			_text.Append('}');
		}

		private void MakeDifferent(List<string> keys)
		{
			var at = _random.Next(keys.Count);

			switch (_random.Next(5))
			{
				case 0:
					keys[at] = "new" + _random.Next(100);
					break;
				case 1:
					keys.RemoveAt(at);
					break;
				case 2:
					keys.RemoveRange(at, keys.Count - at);
					break;
				case 3:
					keys.Add("new" + _random.Next(100));
					break;
				default:
					keys.Reverse(at, keys.Count - at);
					break;
			}
		}

		private void AppendKey(string key)
		{
			_text.Append('"');

			// Now and then the same key in another spelling
			var isRespelled = _random.Next(100) == 0;

			foreach (var c in key)
			{
				if (isRespelled || c < ' ')
					_text.Append('\\').Append('u').Append(((int)c).ToString("x4"));
				else if (c == '"' || c == '\\')
					_text.Append('\\').Append(c);
				else
					_text.Append(c);
			}

			_text.Append('"');
		}

		private void AppendValue(int depth)
		{
			var kind = _random.Next(40);

			if (depth < 3 && kind == 0)
				AppendObject(depth + 1);
			else if (depth < 3 && kind == 1)
				AppendObjects(_random.Next(3), depth + 1);
			else
				_text.Append(kind < 20 ? "1" : kind < 30 ? "\"id\"" : kind < 35 ? "{}" : "null");
		}
	}
}
