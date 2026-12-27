# RuntimeJsonSchemaNode

Namespace `Saesentsessis.Json.Schema`. A compiled schema is a list of nodes, one for each value that it describes, and a list of
properties, one for each declared key. You only need them to look into a schema, for example in a tool. Validation takes a whole
[view](NativeJsonSchema.md#jsonschemaview).

```csharp
using System.Text;
using Saesentsessis.Json.Schema;

public static class SchemaInfo
{
	/// <summary>The required keys of a schema that describes an object, separated by commas.</summary>
	public static string RequiredKeys(in NativeJsonSchema schema)
	{
		var root = schema.Nodes[schema.Nodes.Length - 1];

		if (root.Type != JsonSchemaType.Object)
			return "";

		var result = new StringBuilder();
		var keys = schema.Keys.AsReadOnlySpan();

		for (var i = 0; i < root.RequiredPropertiesCount; i++)
		{
			var property = schema.Properties[root.PropertiesStartIndex + i];

			if (i > 0)
				result.Append(", ");

			result.Append(Encoding.UTF8.GetString(keys.Slice(property.KeyOffset, property.KeyLength)));
		}

		return result.ToString();
	}
}
```

## RuntimeJsonSchemaNode

`Type` says which of the other members mean something. The rest share their memory with them, so don't read them for another type.

| `Type` (`JsonSchemaType`) | Members |
|---|---|
| `Object` | `AllowAdditionalProperties` (`#flexible`), `PropertiesStartIndex`, `RequiredPropertiesCount`, `OptionalPropertiesCount`. The required properties come first. |
| `Array` | `ArrayElementSchemaIndex` (a node), `EnforceUniqueElements` (`#unique`), `UniquePropertyIndex` (which property of the element `#unique(key)` compares, or -1) |
| `String` | `CanBeEmpty`, `HasMinLength` and `MinLength`, `HasMaxLength` and `MaxLength`, `HasAnyLengthBound`, `StringOptions` |
| `Number` | `IsWholeNumber`, `HasMinBound`, `HasMaxBound`, `HasAnyBound`, `NumberOptions`. The limits are `MinLong` and `MaxLong` of a whole number (the smallest and the largest `long` if they aren't set), `MinULong` and `MaxULong` if `IsUnsigned` (a maximum that no `long` can hold; it always has both), otherwise `MinDouble` and `MaxDouble`. |
| `Boolean`, `Any` | None |

`IsNullable` belongs to every type except `Any`, which accepts `null` anyway. `None` and `Reference` don't occur in a compiled schema: a
`#ref` is replaced by the index of the node that it leads to, so a schema can lead back to a node that you have already visited.

## RuntimeJsonSchemaProperty

| | |
|---|---|
| `NodeIndex` | The node of its value |
| `KeyOffset`, `KeyLength` | Where its text is in `NativeJsonSchema.Keys`, in bytes. Keys can share text. |
| `KeyHash` | The FNV-1a hash of the text. Different keys can have the same one. |

## Options

`JsonStringOptions` and `JsonNumberOptions` are the flags behind the properties above.

| `JsonStringOptions` | | `JsonNumberOptions` | |
|---|---|---|---|
| `CanBeEmpty` | `empty: true` | `WholeNumber` | `#number`, otherwise `#decimal` |
| `MinLength` | has `min` | `MinBound` | has `min` |
| `MaxLength` | has `max` | `MaxBound` | has `max` |
| `InRange` | both of them | `InRange` | both of them |
