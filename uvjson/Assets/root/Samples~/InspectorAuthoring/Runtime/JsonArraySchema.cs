using System;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Authoring
{
	[Serializable]
	public sealed class JsonArraySchema : IJsonSchemaNode
	{
		[Tooltip("Schema, that every element in the array must match.")]
		[SerializeReference, SubclassSelector] private IJsonSchemaNode element;
		
		// ToDo: Add support in the future. For now, it's impractical
		// [Tooltip("If set to true, all elements in the array must be unique.")]
		// [SerializeField] private bool uniqueElements;

		public JsonSchemaType Type => JsonSchemaType.Array;
		
		public IJsonSchemaNode Element => element;

		public bool EnforceUniqueElements => false; // uniqueElements;
	}
}