using System;

namespace Saesentsessis.Json.Schema.Authoring
{
	[Serializable]
	public sealed class JsonBooleanSchema : IJsonSchemaNode
	{
		public JsonSchemaType Type => JsonSchemaType.Boolean;
	}
}