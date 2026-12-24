using System;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Authoring
{
	[Serializable]
	public struct JsonSchemaProperty
	{
		[SerializeField] private string key;
		[SerializeReference, SubclassSelector] private IJsonSchemaNode value;

		public string Key => key;
		public IJsonSchemaNode Value => value;
	}
}