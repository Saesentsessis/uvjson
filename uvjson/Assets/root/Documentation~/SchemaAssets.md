# Schema assets

A `.uvjsonschema` file in a project becomes an asset. Its text is compiled when Unity imports it, so players and jobs only load the result.
[Schema format](SchemaFormat.md) describes how to write one.

## JsonSchemaDescriptor

`Saesentsessis.Json.Schema.Authoring.JsonSchemaDescriptor`, an abstract `ScriptableObject`. Use this type for fields that refer to a schema: it fits
imported files and the assets of the *Inspector Authoring* sample.

| | |
|---|---|
| `RuntimeSchema` | The [compiled schema](NativeJsonSchema.md), which is loaded into native memory on first use. It belongs to the asset: don't dispose it. |
| `IsRuntimeSchemaCreated` | Whether it is loaded |
| `DisplayName` | The name of the root in Inspectors |

```csharp
using Saesentsessis.Json.Schema.Authoring;
using UnityEngine;

public class SchemaHolder : MonoBehaviour
{
	[SerializeField] private JsonSchemaDescriptor schema;

	private void Start()
	{
		var view = schema.RuntimeSchema.AsView();
		Debug.Log($"The schema has {view.NodeCount} nodes and {view.PropertyCount} keys.");
	}
}
```

Get `RuntimeSchema` on the main thread; the view from `AsView()` can go to any job. The memory is released when the asset is unloaded or
imported again, and a view is useless after that. So keep the asset referenced while a job works with it, and don't store a view for longer than you
keep the asset.

## JsonSchemaDataBlob

`Saesentsessis.Json.Schema.Authoring.JsonSchemaDataBlob`: the type of an imported file, a `JsonSchemaDescriptor` without anything of its own.

An AssetBundle keeps the schema as the package version that built it wrote it. If the format has changed since, loading it logs an error, and
validation fails with `InvalidSchemaView`. Build such bundles again after updating the package.

## JsonSchemaImporter

`Saesentsessis.Editor.Json.Schema.Importing.JsonSchemaImporter`: the importer of `.uvjsonschema` files. Its Inspector has two settings:

| | |
|---|---|
| *Produce Symbols Asset* | Adds the [names](SchemaSymbols.md) in the file's `#anchor`s and `#ref`s as a second asset. Only for people: validation doesn't use it. |
| *Schema Dependencies* | The names in `#ref` that the file has no `#anchor` for. Assign another schema to each. |

A file with an error, or with a dependency that isn't assigned, doesn't give a schema. The Console says why, with the line and column. Files that
refer to each other in a circle are an error. Within one file, a schema can refer to itself.
