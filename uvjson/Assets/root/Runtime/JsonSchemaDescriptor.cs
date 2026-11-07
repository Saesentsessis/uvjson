using Saesentsessis.Json.Schema.Runtime;
using UnityEngine;

namespace Saesentsessis.Json.Schema
{
	public abstract class JsonSchemaDescriptor : ScriptableObject
	{
		[SerializeField] private string displayName = "Root";
		
		public string DisplayName => displayName;
		
		public abstract bool IsRuntimeSchemaCreated { get; }
		
		public abstract ref readonly NativeJsonSchema RuntimeSchema { get; }
	}
}