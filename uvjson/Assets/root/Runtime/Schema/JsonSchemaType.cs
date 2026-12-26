namespace Saesentsessis.Json.Schema
{
	public enum JsonSchemaType : ushort
	{
		/// <summary>No type: never in a compiled schema.</summary>
		None = 0,
		Object = 1,
		Array = 2,
		String = 3,
		Number = 4,
		Boolean = 5,
		Reference = 6,
		/// <summary>Any value, null too.</summary>
		Any = 7,
	}
}