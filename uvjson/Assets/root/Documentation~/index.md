# Unity Validator for JSON

This manual describes the schema format and every public type of the package. For an introduction and how to install the package, read the
[README](https://github.com/Saesentsessis/uvjson#readme).

## Validating

| Page | What it is for |
|---|---|
| [JsonValidator](JsonValidator.md) | The functions that check a document, right away or in a job |
| [JsonValidationOptions](JsonValidationOptions.md) | Switches for a call |
| [JsonValidationContext](JsonValidationContext.md) | The memory that validation needs, and its limits |
| [JsonOperationResult](JsonOperationResult.md) | The verdict: what is wrong, and where |
| [JsonOperationError](JsonOperationError.md) | Every error code, with an example |
| [JsonBatch and JsonPayload](JsonBatch.md) | Many documents at once, on all worker threads |
| [Validation jobs](ValidationJobs.md) | Ready-made jobs that take pointers |

## Schemas

| Page | What it is for |
|---|---|
| [Schema format](SchemaFormat.md) | How to write a `.uvjsonschema` file |
| [Schema assets](SchemaAssets.md) | `.uvjsonschema` files in a project: `JsonSchemaDescriptor`, `JsonSchemaDataBlob`, `JsonSchemaImporter` |
| [JsonSchemas](JsonSchemas.md) | Schemas of your C# types: `JsonSchemas`, `JsonSchemasMenu` |
| [Schema attributes](SchemaAttributes.md) | `[JsonSchema]`, `[JsonOptional]`, `[JsonNullable]`, `[JsonRange]`, `[JsonLength]`, `[JsonUnique]` |
| [NativeJsonSchema and JsonSchemaView](NativeJsonSchema.md) | A compiled schema in memory, and how to make one from text while the game runs |
| [RuntimeJsonSchemaNode](RuntimeJsonSchemaNode.md) | What a compiled schema consists of |
| [Schema symbols](SchemaSymbols.md) | The names in `#anchor` and `#ref` |

## Namespaces

| Namespace | Contains |
|---|---|
| `Saesentsessis.Json.Schema` | Compiled schemas |
| `Saesentsessis.Json.Schema.Validation` | `JsonValidator`, its context and options, batches |
| `Saesentsessis.Json.Schema.Results` | `JsonOperationResult` and `JsonOperationError` |
| `Saesentsessis.Json.Schema.Jobs` | Validation jobs |
| `Saesentsessis.Json.Schema.Authoring` | Schema assets, `JsonSchemas`, schema symbols |
| `Saesentsessis.Json.Schema.Attributes` | Attributes for C# types |
| `Saesentsessis.Editor.Json.Schema.Importing`, `.Windows` | The importer and the menu commands (Editor only) |

Types of the *Inspector Authoring* and *Validation Rules* samples belong to your project after the import, and aren't described here.
