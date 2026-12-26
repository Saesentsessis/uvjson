using System;

namespace Saesentsessis.Json.Schema.Attributes
{
	/// <summary>The key of this field can be missing in the JSON. Without it, that is an error.</summary>
	[AttributeUsage(AttributeTargets.Field)]
	public sealed class JsonOptionalAttribute : Attribute
	{
	}
}
