# NativeJsonSchema and JsonSchemaView

Namespace `Saesentsessis.Json.Schema`.

## NativeJsonSchema

A compiled schema with its native memory. There are two ways to get one, and they differ in who disposes it:

- From the [RuntimeSchema](SchemaAssets.md) of an asset. The asset owns it: don't dispose it.
- From text, with [TryCompile](#schemas-from-text). It is yours: dispose it.

| | |
|---|---|
| `TryCompile(text, allocator, out schema, out result)` | Makes a schema from text, see [below](#schemas-from-text) |
| `Dispose()` | Frees the memory of a schema from `TryCompile` |
| `AsView()` | The view that [JsonValidator](JsonValidator.md) takes. A default view if the schema isn't created. |
| `IsCreated` | Whether it has any memory |
| `Nodes` | [Its values](RuntimeJsonSchemaNode.md). The last one is the root. |
| `Properties` | The declared keys of all objects |
| `Keys` | The text of these keys |
| `InvalidNodeIndex` | A constant that is never the index of a node |

## Schemas from text

`NativeJsonSchema.TryCompile` makes a schema while the game runs, without an asset. The text is what you would write into a
[`.uvjsonschema` file](SchemaFormat.md), for example limits that your server sends, or the schema of a mod:

```csharp
using System;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using UnityEngine;

public sealed class DownloadedSchema : IDisposable
{
	private NativeJsonSchema _schema;

	public bool TryLoad(string schemaText)
	{
		if (NativeJsonSchema.TryCompile(schemaText, Allocator.Persistent, out var schema, out var error) == false)
		{
			Debug.LogError(error.ToString(schemaText));
			return false;
		}

		_schema.Dispose(); // the one before, if there is one
		_schema = schema;
		return true;
	}

	public bool IsValid(string json)
	{
		var view = _schema.AsView();
		var context = JsonValidationContext.ForSchema(view, JsonValidationContext.DefaultMaxDepth, Allocator.Temp);

		JsonValidator.ValidateSchemaUtf16(json, view, JsonValidationOptions.None, ref context, out var result);
		context.Dispose();

		return result.ErrorCode == JsonOperationError.None;
	}

	public void Dispose() => _schema.Dispose();
}
```

- The text can be UTF-8 (`ReadOnlySpan<byte>`, `byte[]`) or a `string` (`ReadOnlySpan<char>`).
- If the text has an error, the method returns `false`, the schema isn't created, and the [result](JsonOperationResult.md) says what is wrong and where.
  Positions are in bytes or in chars, like the text that you passed.
- You can use the text again or throw it away afterwards: the schema doesn't point to it.
- Jobs need a schema made with `Allocator.TempJob` or `Allocator.Persistent`.
- It works on any thread, but not in Burst code.

> [!WARNING]
> Before you compile text from outside your game, check its length. There is no limit, and the time that compiling takes grows with the text: about
> 4 ms for 1.5 MB on an i5-11400F.

> [!NOTE]
> A `#ref` needs an `#anchor` in the same text. In a file, you can assign another schema to it in the Inspector, but text has no Inspector.

## JsonSchemaView

A read-only view of a compiled schema, like `NativeArray<T>.ReadOnly`. It is small, needs no disposing, and can be a field of a job and be used in Burst.

| | |
|---|---|
| `IsCreated` | Whether it can be used. If not, validation fails with `InvalidSchemaView`. |
| `Nodes`, `NodeCount`, `RootIndex` | The nodes, and which of them is the root |
| `Properties`, `PropertyCount` | The declared keys |
| `Keys`, `KeyByteCount` | The text of these keys, as UTF-8 |

It is valid only as long as the schema is. The view of a schema from `TryCompile` ends when you dispose that. A view of an asset ends when the asset is unloaded or imported again; one from
[JsonSchemas](JsonSchemas.md) lasts until scripts reload.

In the Editor, Unity's safety system checks that, as it does for native arrays. These throw an `InvalidOperationException`:

- validating with a view whose schema is gone, or scheduling a job that has one as a field
- disposing a schema while a job that has its view as a field is running
- scheduling a job whose view was never assigned. Elsewhere, validating with such a view fails with `InvalidSchemaView`.

Players don't check, and neither does anything that uses the pointers directly. As with native arrays, the elements of a `NativeArray` in a job can't
contain a view. For many documents with their own schemas use [JsonPayload](JsonBatch.md#jsonpayload).
