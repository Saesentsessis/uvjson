using System;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Authoring
{
	[Serializable]
	public sealed class JsonReferenceSchema : IJsonSchemaNode
	{
		[SerializeField] private JsonSchemaDescriptorAsset reference;
		
		public JsonSchemaType Type => JsonSchemaType.Reference;
		
		public JsonSchemaDescriptor Reference => reference;
	}
}