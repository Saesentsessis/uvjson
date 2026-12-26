using System;

namespace Saesentsessis.Json.Schema.Attributes
{
	/// <summary>
	/// Makes a schema from a class or struct as <see cref="UnityEngine.JsonUtility"/> reads it. Get it with <see cref="JsonSchemas"/>.
	/// </summary>
	/// <remarks>
	/// Only the outermost type is marked, the types of its fields are included. For a closed generic type, or one you can't edit:
	/// <c>[assembly: JsonSchema(typeof(Document&lt;ShopConfig&gt;))]</c>.
	/// </remarks>
	[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Assembly, AllowMultiple = true, Inherited = false)]
	public sealed class JsonSchemaAttribute : Attribute
	{
		/// <summary>On a class or struct.</summary>
		public JsonSchemaAttribute()
		{
		}

		/// <summary>On an assembly.</summary>
		public JsonSchemaAttribute(Type type) => Type = type;

		/// <summary>The type that an assembly names, or null.</summary>
		public Type Type { get; }
	}
}
