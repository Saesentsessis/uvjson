using System;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Authoring
{
	[Serializable]
	public sealed class JsonReferenceSchema : IJsonSchemaNode
	{
		[Tooltip("Another schema asset, or a .uvjsonschema file.")]
		[SerializeField] private JsonSchemaDescriptor reference;

		[Tooltip("Null is accepted too: #nullable in a .uvjsonschema.")]
		[SerializeField] private bool nullable;
		
		public JsonSchemaType Type => JsonSchemaType.Reference;
		public bool IsNullable => nullable;
		
		public JsonSchemaDescriptor Reference => reference;
	}
}