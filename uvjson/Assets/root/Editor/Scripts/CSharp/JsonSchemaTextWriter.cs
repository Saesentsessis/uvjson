using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Saesentsessis.Editor.Json.Schema.CSharp
{
	/// <summary>Writes the text of a <c>.uvjsonschema</c> for a type.</summary>
	internal sealed class JsonSchemaTextWriter
	{
		public const string BooleanTag = "#bool";

		private readonly StringBuilder _text = new();

		// Types that are used more than once. A name is written as an anchor the first time
		private readonly Dictionary<JsonObjectNode, string> _names = new();
		private readonly HashSet<string> _usedNames = new();
		private int _indent;

		private JsonSchemaTextWriter()
		{
		}

		public static string Write(JsonObjectNode root)
		{
			var writer = new JsonSchemaTextWriter();
			writer.WriteObject(root);
			writer._text.Append('\n');

			return writer._text.ToString();
		}

		/// <summary>A tag with those of its limits that aren't null.</summary>
		public static string TagWithLimits(string tag, string min, string max)
		{
			if (min == null)
				return max == null ? tag : $"{tag}(max: {max})";

			return max == null ? $"{tag}(min: {min})" : $"{tag}(min: {min}, max: {max})";
		}

		/// <summary>A name of letters, digits and underscores: <c>Document_List_Int32</c> for <c>Document&lt;List&lt;int&gt;&gt;</c>.</summary>
		public static string IdentifierOf(Type type)
		{
			var builder = new StringBuilder();
			AppendName(builder, type);

			return builder.ToString();
		}

		public static string Format(double value)
		{
			var text = value.ToString("R", CultureInfo.InvariantCulture);

			// "R" can lose the last digit on Mono
			return double.Parse(text, CultureInfo.InvariantCulture) == value ? text : value.ToString("G17", CultureInfo.InvariantCulture);
		}

		private void WriteNode(JsonTypeNode node)
		{
			switch (node)
			{
				case JsonValueNode value:
					_text.Append(value.Tag);
					break;
				case JsonArrayNode array:
					WriteArray(array);
					break;
				case JsonObjectNode type:
					WriteObject(type);
					break;
				default:
					throw new ArgumentOutOfRangeException(nameof(node));
			}
		}

		private void WriteArray(JsonArrayNode array)
		{
			if (array.IsUnique)
			{
				_text.Append("#unique");

				if (array.UniqueKey != null)
					_text.Append("(\"").Append(array.UniqueKey).Append("\")");

				_text.Append(' ');
			}

			_text.Append("[ ");
			WriteNode(array.Element);
			_text.Append(" ]");
		}

		private void WriteObject(JsonObjectNode node)
		{
			if (node.UseCount > 1)
			{
				if (_names.TryGetValue(node, out var knownName))
				{
					_text.Append("#ref(").Append(knownName).Append(')');
					return;
				}

				var name = MakeName(node.Type);
				_names.Add(node, name);
				_text.Append("#anchor(").Append(name).Append(") ");
			}

			// Unknown keys are allowed: JsonUtility ignores them, and newer documents have to work with older versions of a game
			_text.Append("#flexible {");
			_indent++;

			for (var i = 0; i < node.Fields.Count; i++)
			{
				_text.Append(i == 0 ? "\n" : ",\n").Append('\t', _indent);
				WriteField(node.Fields[i]);
			}

			_indent--;

			if (node.Fields.Count > 0)
				_text.Append('\n').Append('\t', _indent);

			_text.Append('}');
		}

		private void WriteField(in JsonTypeField field)
		{
			if (field.IsOptional)
				_text.Append("#optional ");

			// The name of a C# field never has a character that JSON would escape
			_text.Append('"').Append(field.Name).Append("\": ");

			if (field.IsNullable)
				_text.Append("#nullable ");

			WriteNode(field.Node);
		}

		private string MakeName(Type type)
		{
			var name = IdentifierOf(type);
			var number = 2;

			for (var candidate = name; ; candidate = name + "_" + number++)
			{
				if (_usedNames.Add(candidate))
					return candidate;
			}
		}

		private static void AppendName(StringBuilder builder, Type type)
		{
			foreach (var c in type.Name)
			{
				if (c == '`')
					break;

				if (char.IsLetterOrDigit(c) || c == '_')
					builder.Append(c);
			}

			if (type.IsArray)
				builder.Append("Array");

			if (type.IsGenericType == false)
				return;

			foreach (var argument in type.GetGenericArguments())
				AppendName(builder.Append('_'), argument);
		}
	}
}
