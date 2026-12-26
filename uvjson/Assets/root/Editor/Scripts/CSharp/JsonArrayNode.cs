namespace Saesentsessis.Editor.Json.Schema.CSharp
{
	internal sealed class JsonArrayNode : JsonTypeNode
	{
		public JsonArrayNode(JsonTypeNode element) => Element = element;

		public JsonTypeNode Element { get; }
		public bool IsUnique { get; set; }

		/// <summary>The field of the elements that <c>#unique</c> compares, or null for the elements themselves.</summary>
		public string UniqueKey { get; set; }
	}
}
