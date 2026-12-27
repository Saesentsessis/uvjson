using System.Globalization;
using System.Text;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Utils
{
	internal struct JsonWriter
	{
		private const string IndentString = "    ";
		
		private readonly StringBuilder _writer;
		private int _indent;
		private bool _newLine;

		public int Indent => _indent;
		
		public JsonWriter(StringBuilder writer, int indent = 0)
		{
			_writer = writer;
			_indent = indent;
			_newLine = true;
		}

		public void Append(char value)
		{
			if (_newLine)
				AppendIndent(_indent);
			
			_writer.Append(value);
		}

		public void AppendRaw(char value)
		{
			_writer.Append(value);
		}

		public void Append(long value)
		{
			if (_newLine)
				AppendIndent(_indent);
			
			_writer.Append(value);
		}

		public void AppendRaw(long value)
			=> _writer.Append(value);

		public void AppendRaw(ulong value)
			=> _writer.Append(value);

		public void Append(double value)
		{
			if (_newLine)
				AppendIndent(_indent);

			AppendRaw(value);
		}

		// With a point, whatever the system's language, and every digit it takes to read the same value back
		public void AppendRaw(double value)
			=> _writer.Append(value.ToString("R", CultureInfo.InvariantCulture));

		public void Append(string value)
		{
			if (_newLine)
				AppendIndent(_indent);

			_writer.Append(value);
		}

		public void AppendRaw(string value)
			=> _writer.Append(value);

		public void Append(bool value)
		{
			if (_newLine)
				AppendIndent(_indent);
			
			_writer.Append(value ? "true" : "false");
		}

		public void AppendRaw(bool value)
			=> _writer.Append(value ? "true" : "false");

		public void AppendLine()
		{
			_writer.AppendLine();
			_newLine = true;
		}
		
		public void AppendLine(string value)
		{
			if (_newLine)
				AppendIndent(_indent);
			
			_writer.AppendLine(value);
			_newLine = true;
		}

		public void IncrementIndent()
		{
			_indent++;
		}

		public void DecrementIndent()
		{
			_indent = math.max(_indent - 1, 0);
		}

		public void Trim()
		{
			var last = _writer.Length - 1;

			while (_writer[last] is ' ' or '\n')
			{
				_writer.Length--;
				last--;
			}
		}
		
		private void AppendIndent(int indent)
		{
			while (indent > 0)
			{
				indent--;
				_writer.Append(IndentString);
			}
			
			_newLine = false;
		}

		public override string ToString()
		{
			return _writer.ToString();
		}
	}
}