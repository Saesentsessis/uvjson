# Schema symbols

Namespace `Saesentsessis.Json.Schema.Authoring`. A compiled schema has the text of its keys, but not the names in `#anchor(Name)` and
`#ref(Name)`. The importer can store these in a second asset next to the schema (*Produce Symbols Asset*). The Inspector uses it to show the names,
and your own tools can too. Validation doesn't need it, so don't reference it from your game.

```csharp
using System.Text;
using Saesentsessis.Json.Schema.Authoring;

public static class SymbolsExample
{
	/// <summary>The name of a node, or null if it has none.</summary>
	public static string NameOf(JsonSchemaSymbolsDataBlob asset, int nodeIndex)
	{
		ref readonly var symbols = ref asset.Symbols;

		return symbols.NodeToRangeMap.TryGetValue(nodeIndex, out var range)
			? Encoding.UTF8.GetString(symbols.Get(range))
			: null;
	}
}
```

## JsonSchemaSymbolsDataBlob

| | |
|---|---|
| `Symbols` | The names, loaded on first use. They belong to the asset: don't dispose them. |
| `ByteSize` | The size of the asset's data |

## NativeJsonSchemaSymbols

| | |
|---|---|
| `NodeToRangeMap` | From the index of a [node](RuntimeJsonSchemaNode.md) to its name |
| `HashToRangeMap` | The names by their FNV-1a hash. Of names with the same hash it has only one. |
| `Get(range)` | The text of a name, as UTF-8 |
| `Text`, `GetElementAt(index)` | The text of all names together. Names can share parts of it. |
| `IsCreated` | Whether it has any data |
