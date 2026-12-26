using System;

namespace Saesentsessis.Json.Schema.Attributes
{
	/// <summary>
	/// The value of this field can be <c>null</c> in the JSON. Without it, that is an error. On a list it is about the list, not its elements.
	/// </summary>
	[AttributeUsage(AttributeTargets.Field)]
	public sealed class JsonNullableAttribute : Attribute
	{
	}
}
