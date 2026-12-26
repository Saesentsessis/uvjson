using System;

namespace Saesentsessis.Json.Schema.Authoring
{
	/// <summary>Any value at all: <c>#any</c> in a .uvjsonschema.</summary>
	[Serializable]
	public sealed class JsonAnySchema : IJsonSchemaNode
	{
		public JsonSchemaType Type => JsonSchemaType.Any;

		// Null is one of the values already
		public bool IsNullable => false;
	}
}
