using System;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Authoring
{
	[Serializable]
	public struct JsonSchemaProperty
	{
		[SerializeField, Delayed] private string key;
#if UVJSON_MACKYSOFT
		[SerializeReference, SubclassSelector]
#else
		[SerializeReference, SubclassPicker]
#endif
		private IJsonSchemaNode value;

		public string Key => key;
		public IJsonSchemaNode Value => value;
	}
}