using System;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Authoring
{
	[Serializable]
	public sealed class JsonBooleanSchema : IJsonSchemaNode
	{
		[Tooltip("Null is accepted too: #nullable in a .uvjsonschema.")]
		[SerializeField] private bool nullable;

		public JsonSchemaType Type => JsonSchemaType.Boolean;
		public bool IsNullable => nullable;
	}
}