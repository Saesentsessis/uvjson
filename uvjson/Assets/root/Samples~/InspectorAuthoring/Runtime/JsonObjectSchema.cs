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

		[Tooltip("Null is accepted too: #nullable in a .uvjsonschema.")]
		[SerializeField] private bool nullable;
		
		public JsonSchemaType Type => JsonSchemaType.Object;
		public bool IsNullable => nullable;
		public int TotalPropertyCount => required.Length + optional.Length;
		public int RequiredPropertyCount => required.Length;
		public int OptionalPropertyCount => optional.Length;
		public ReadOnlySpan<JsonSchemaProperty> Required => required.AsSpan();
		public ReadOnlySpan<JsonSchemaProperty> Optional => optional.AsSpan();
		public bool AllowAdditionalProperties => allowAdditionalProperties;
	}
}