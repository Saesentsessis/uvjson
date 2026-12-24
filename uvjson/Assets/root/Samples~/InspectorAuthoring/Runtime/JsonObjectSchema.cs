using System;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Authoring
{
	[Serializable]
	public sealed class JsonObjectSchema : IJsonSchemaNode
	{
		[SerializeField] private JsonSchemaProperty[] required;
		[SerializeField] private JsonSchemaProperty[] optional;
		[SerializeField] private bool allowAdditionalProperties;
		
		public JsonSchemaType Type => JsonSchemaType.Object;
		public int TotalPropertyCount => required.Length + optional.Length;
		public int RequiredPropertyCount => required.Length;
		public int OptionalPropertyCount => optional.Length;
		public ReadOnlySpan<JsonSchemaProperty> Required => required.AsSpan();
		public ReadOnlySpan<JsonSchemaProperty> Optional => optional.AsSpan();
		public bool AllowAdditionalProperties => allowAdditionalProperties;
	}
}