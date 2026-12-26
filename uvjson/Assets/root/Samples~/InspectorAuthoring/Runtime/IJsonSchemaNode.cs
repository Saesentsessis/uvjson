namespace Saesentsessis.Json.Schema.Authoring
{
	public interface IJsonSchemaNode
	{
		JsonSchemaType Type { get; }

		/// <summary>Null is accepted too: <c>#nullable</c> in a .uvjsonschema.</summary>
		bool IsNullable { get; }
	}
}