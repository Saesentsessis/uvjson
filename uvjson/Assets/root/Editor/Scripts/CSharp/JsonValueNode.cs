namespace Saesentsessis.Editor.Json.Schema.CSharp
{
	/// <summary>A number, string or boolean.</summary>
	internal sealed class JsonValueNode : JsonTypeNode
	{
		public JsonValueNode(string tag) => Tag = tag;

		/// <summary>As it is in the schema, with its limits: <c>#number(min: 0)</c>.</summary>
		public string Tag { get; }

		/// <summary>Whether <c>#unique(key)</c> can compare it.</summary>
		public bool CanBeUniqueKey => Tag != JsonSchemaTextWriter.BooleanTag;
	}
}
