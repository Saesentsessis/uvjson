using Unity.Collections;

namespace Saesentsessis.Json.Schema.Validation
{
	public readonly struct PositionInText
	{
		private readonly int _line;
		private readonly int _column;

		public PositionInText(int line, int column)
		{
			_line = line;
			_column = column;
		}

		public override string ToString()
		{
			return $"{_line}:{_column}";
		}

		public FixedString64Bytes ToFixedString()
		{
			var result = new FixedString64Bytes();
			result.Append(_line);
			result.Append(':');
			result.Append(_column);
			return result;
		}
	}
}