using UnityEngine;

namespace Saesentsessis.Json.Schema.Authoring
{
	public abstract class JsonSchemaDescriptor : ScriptableObject
	{
		[SerializeField, Delayed] private string displayName = "Root";
		
		public string DisplayName => displayName;
		
		public abstract bool IsRuntimeSchemaCreated { get; }
		
		public abstract ref readonly NativeJsonSchema RuntimeSchema { get; }
	}
}