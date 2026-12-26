# NativeJsonSchema and JsonSchemaView

Namespace `Saesentsessis.Json.Schema`.

## NativeJsonSchema

A compiled schema with its native memory. You get one from the [RuntimeSchema](SchemaAssets.md) of an asset, which owns it: don't dispose it.

| | |
|---|---|
| `AsView()` | The view that [JsonValidator](JsonValidator.md) takes. A default view if the schema isn't created. |
| `IsCreated` | Whether it has any memory |
| `Nodes` | [Its values](RuntimeJsonSchemaNode.md). The last one is the root. |
| `Properties` | The declared keys of all objects |
| `Keys` | The text of these keys |
| `InvalidNodeIndex` | A constant that is never the index of a node |

## JsonSchemaView

A read-only view of a compiled schema, like `NativeArray<T>.ReadOnly`. It is small, needs no disposing, and can be a field of a job and be used in Burst.

| | |
|---|---|
| `IsCreated` | Whether it can be used. If not, validation fails with `InvalidSchemaView`. |
| `Nodes`, `NodeCount`, `RootIndex` | The nodes, and which of them is the root |
| `Properties`, `PropertyCount` | The declared keys |
| `Keys`, `KeyByteCount` | The text of these keys, as UTF-8 |

It is valid only as long as the schema is. A view of an asset ends when the asset is unloaded or imported again; one from
[JsonSchemas](JsonSchemas.md) lasts until scripts reload.

In the Editor, Unity's safety system checks that, as it does for native arrays. These throw an `InvalidOperationException`:

- validating with a view whose schema is gone, or scheduling a job that has one as a field
- disposing a schema while a job that has its view as a field is running
- scheduling a job whose view was never assigned. Elsewhere, validating with such a view fails with `InvalidSchemaView`.

Players don't check, and neither does anything that uses the pointers directly. As with native arrays, the elements of a `NativeArray` in a job can't
contain a view. For many documents with their own schemas use [JsonPayload](JsonBatch.md#jsonpayload).
