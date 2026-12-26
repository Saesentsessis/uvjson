using System;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Authoring
{
	[Serializable]
	public sealed class JsonArraySchema : IJsonSchemaNode
	{
		[Tooltip("Schema, that every element in the array must match.")]
#if UVJSON_MACKYSOFT
		[SerializeReference, SubclassSelector]
#else
		[SerializeReference, SubclassPicker]
#endif
		private IJsonSchemaNode element;
		
		[Tooltip("No two elements can be equal: #unique in a .uvjsonschema. Not for arrays of arrays.")]
		[SerializeField] private bool uniqueElements;

		[Tooltip("Only for arrays of objects, which need it: the key whose value no two elements share. It has to be a number or a string.")]
		[SerializeField, Delayed] private string uniqueKey;

		[Tooltip("Null is accepted too: #nullable in a .uvjsonschema.")]
		[SerializeField] private bool nullable;

		public JsonSchemaType Type => JsonSchemaType.Array;
		public bool IsNullable => nullable;
		
		public IJsonSchemaNode Element => element;

		public bool EnforceUniqueElements => uniqueElements;

		/// <summary>What the elements are compared by, if they are objects. Empty for others.</summary>
		public string UniqueKey => uniqueKey ?? string.Empty;
	}
}