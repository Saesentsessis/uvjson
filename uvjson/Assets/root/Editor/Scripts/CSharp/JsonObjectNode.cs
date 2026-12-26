using System;
using System.Collections.Generic;

namespace Saesentsessis.Editor.Json.Schema.CSharp
{
	/// <summary>A class or struct. There is one node per type, however often it is used.</summary>
	internal sealed class JsonObjectNode : JsonTypeNode
	{
		public JsonObjectNode(Type type) => Type = type;

		public Type Type { get; }
		public List<JsonTypeField> Fields { get; } = new();

		/// <summary>How many fields and lists have this type, plus one for the root.</summary>
		public int UseCount { get; set; } = 1;

		public bool TryGetField(string name, out JsonTypeField field)
		{
			foreach (var candidate in Fields)
			{
				if (candidate.Name != name)
					continue;

				field = candidate;
				return true;
			}

			field = default;
			return false;
		}
	}
}
