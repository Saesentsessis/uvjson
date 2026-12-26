using System.Text;
using Saesentsessis.Json.Schema.Utils;

namespace Saesentsessis.Editor.Json.Schema.Windows
{
	/// <summary>Adds colours to the text of a schema, the same ones as in the previews of schema assets (<see cref="JsonUtils"/>).</summary>
	internal static class SchemaTextHighlighter
	{
		/// <summary>The text with rich text tags. None of them spans more than one line.</summary>
		public static string Highlight(string text)
		{
			var result = new StringBuilder(text.Length * 3);
			var depth = 0;

			for (var i = 0; i < text.Length;)
			{
				switch (text[i])
				{
					case '#':
						i = AppendTag(result, text, i);
						break;
					case '"':
						i = AppendPlain(result, text, i, FindStringEnd(text, i));
						break;
					case '{' or '[':
						AppendBracket(result, text[i++], depth++);
						break;
					case '}' or ']':
						AppendBracket(result, text[i++], --depth);
						break;
					default:
						result.Append(text[i++]);
						break;
				}
			}

			return result.ToString();
		}

		private static int AppendTag(StringBuilder result, string text, int start)
		{
			var end = start + 1;

			while (end < text.Length && char.IsLetter(text[end]))
				end++;

			var optionsEnd = FindOptionsEnd(text, end);
			var name = text.Substring(start, end - start);

			switch (name)
			{
				case "#nullable" or "#flexible" or "#optional" or "#unique":
					result.Append(JsonUtils.InfoColor);
					AppendPlain(result, text, start, optionsEnd);
					result.Append(JsonUtils.ColorEndingString);
					break;
				case "#anchor" or "#ref":
					result.Append(JsonUtils.TypeColor);
					AppendPlain(result, text, start, optionsEnd);
					result.Append(JsonUtils.ColorEndingString);
					break;
				default:
					result.Append(JsonUtils.TypeColor).Append(name).Append(JsonUtils.ColorEndingString);

					if (optionsEnd > end)
					{
						result.Append(JsonUtils.InfoColor);
						AppendPlain(result, text, end, optionsEnd);
						result.Append(JsonUtils.ColorEndingString);
					}

					break;
			}

			return optionsEnd;
		}

		private static void AppendBracket(StringBuilder result, char bracket, int depth)
		{
			var colors = JsonUtils.ColorStrings;
			result.Append(colors[depth < 0 ? 0 : depth % colors.Length]).Append(bracket).Append(JsonUtils.ColorEndingString);
		}

		private static int AppendPlain(StringBuilder result, string text, int start, int end)
		{
			for (var i = start; i < end; i++)
			{
				result.Append(text[i]);

				// The field of a property is <Name>k__BackingField. An empty tag keeps Unity from reading <b> or <i> as one
				if (text[i] == '<')
					result.Append("<b></b>");
			}

			return end;
		}

		// After the closing parenthesis, or where the tag ends if there is none
		private static int FindOptionsEnd(string text, int start)
		{
			if (start >= text.Length || text[start] != '(')
				return start;

			for (var i = start; i < text.Length;)
			{
				if (text[i] == ')')
					return i + 1;

				i = text[i] == '"' ? FindStringEnd(text, i) : i + 1;
			}

			return text.Length;
		}

		// After the closing quote
		private static int FindStringEnd(string text, int start)
		{
			for (var i = start + 1; i < text.Length; i++)
			{
				if (text[i] == '\\')
					i++;
				else if (text[i] == '"')
					return i + 1;
			}

			return text.Length;
		}
	}
}
