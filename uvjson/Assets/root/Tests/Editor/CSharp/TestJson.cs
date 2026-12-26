using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Saesentsessis.Tests.Editor.Json.Schema.CSharp
{
	/// <summary>
	/// Reads and writes valid JSON as a tree: a list of keys and values, a list of values, or the text of a number, literal or string with its quotes.
	/// </summary>
	internal static class TestJson
	{
		public sealed class Object : List<KeyValuePair<string, object>>
		{
			public bool TryGet(string key, out object value)
			{
				foreach (var pair in this)
				{
					if (pair.Key != key)
						continue;

					value = pair.Value;
					return true;
				}

				value = null;
				return false;
			}
		}

		public static object Parse(string json)
		{
			var index = 0;
			return ParseValue(json, ref index);
		}

		public static string Write(object value)
		{
			var builder = new StringBuilder();
			Write(builder, value);

			return builder.ToString();
		}

		/// <summary>The text of a string token.</summary>
		public static string Decode(string token)
		{
			var builder = new StringBuilder();

			for (var i = 1; i < token.Length - 1; i++)
			{
				if (token[i] != '\\')
				{
					builder.Append(token[i]);
					continue;
				}

				i++;

				if (token[i] == 'u')
				{
					builder.Append((char)int.Parse(token.Substring(i + 1, 4), NumberStyles.HexNumber));
					i += 4;
				}
				else
				{
					var escape = "bfnrt".IndexOf(token[i]);
					builder.Append(escape < 0 ? token[i] : "\b\f\n\r\t"[escape]);
				}
			}

			return builder.ToString();
		}

		private static object ParseValue(string json, ref int index)
		{
			SkipWhitespaces(json, ref index);

			switch (json[index])
			{
				case '{':
					var result = new Object();

					for (index++; TryContinue(json, ref index, '}');)
					{
						var key = Decode(ParseToken(json, ref index));
						TryContinue(json, ref index, '\0');
						result.Add(new KeyValuePair<string, object>(key, ParseValue(json, ref index)));
					}

					return result;
				case '[':
					var list = new List<object>();

					for (index++; TryContinue(json, ref index, ']');)
						list.Add(ParseValue(json, ref index));

					return list;
				default:
					return ParseToken(json, ref index);
			}
		}

		// Skips a comma or colon too: the input is valid
		private static bool TryContinue(string json, ref int index, char end)
		{
			SkipWhitespaces(json, ref index);

			if (json[index] == ',' || json[index] == ':')
			{
				index++;
				SkipWhitespaces(json, ref index);
			}

			if (json[index] != end)
				return true;

			index++;
			return false;
		}

		private static string ParseToken(string json, ref int index)
		{
			var start = index;

			if (json[index] == '"')
			{
				for (index++; json[index] != '"'; index++)
				{
					if (json[index] == '\\')
						index++;
				}

				index++;
			}
			else
			{
				while (index < json.Length && ",:{}[]\" \t\r\n".IndexOf(json[index]) < 0)
					index++;
			}

			return json.Substring(start, index - start);
		}

		private static void SkipWhitespaces(string json, ref int index)
		{
			while (index < json.Length && char.IsWhiteSpace(json[index]))
				index++;
		}

		private static void Write(StringBuilder builder, object value)
		{
			switch (value)
			{
				case Object pairs:
					builder.Append('{');

					for (var i = 0; i < pairs.Count; i++)
					{
						builder.Append(i == 0 ? "\"" : ",\"").Append(pairs[i].Key).Append("\":");
						Write(builder, pairs[i].Value);
					}

					builder.Append('}');
					break;
				case List<object> list:
					builder.Append('[');

					for (var i = 0; i < list.Count; i++)
					{
						if (i > 0)
							builder.Append(',');

						Write(builder, list[i]);
					}

					builder.Append(']');
					break;
				default:
					builder.Append((string)value);
					break;
			}
		}
	}
}
