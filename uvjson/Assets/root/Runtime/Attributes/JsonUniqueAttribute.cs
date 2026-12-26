using System;

namespace Saesentsessis.Json.Schema.Attributes
{
	/// <summary>
	/// No two elements of this list are equal. For a list of objects, name the field to compare: <c>[JsonUnique("id")]</c>.
	/// </summary>
	[AttributeUsage(AttributeTargets.Field)]
	public sealed class JsonUniqueAttribute : Attribute
	{
		public JsonUniqueAttribute()
		{
		}

		public JsonUniqueAttribute(string key) => Key = key;

		/// <summary>The field of the elements that is compared, or null for the elements themselves.</summary>
		public string Key { get; }
	}
}
