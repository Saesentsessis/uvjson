# JsonValidator

`Saesentsessis.Json.Schema.Validation.JsonValidator`, a static class.

| Function | Checks |
|---|---|
| `ValidateUtf8` | that UTF-8 bytes are valid JSON |
| `ValidateUtf16` | the same for a `string` or chars |
| `ValidateSchemaUtf8` | that UTF-8 bytes are valid JSON that matches a schema |
| `ValidateSchemaUtf16` | the same for a `string` or chars |

```csharp
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;

public static class JsonCheck
{
	public static bool IsValid(string json)
	{
		var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Temp);

		JsonValidator.ValidateUtf16(json, JsonValidationOptions.None, ref context, out var result);
		context.Dispose();

		return result.ErrorCode == JsonOperationError.None;
	}
}
```

For many documents, create the context once and keep it: see [its notes](JsonValidationContext.md#notes).

## Parameters

| Parameter | |
|---|---|
| `ReadOnlySpan<byte>`, `ReadOnlySpan<char>`, or `data` and `length` | The document. `length` is in bytes for UTF-8 and in chars for UTF-16. Nothing past the end is read, so no padding is needed. |
| `in JsonSchemaView schema` | Only for the schema functions. See [Schema assets](SchemaAssets.md) and [JsonSchemas](JsonSchemas.md) for where to get one. |
| `JsonValidationOptions options` | [Switches](JsonValidationOptions.md); `None` for the defaults. |
| `ref JsonValidationContext context` | [Memory and limits](JsonValidationContext.md). There are also overloads that take it as `NativeReference<JsonValidationContext>`. |
| `out JsonOperationResult result` | [The verdict](JsonOperationResult.md). It is always written. |

## Notes

- The functions are compiled with Burst and can be called from C# and from your own Burst code, on any thread. A context can only be
  used by one thread at a time.
- They allocate nothing, and don't throw because of the document.
- Validation stops at the first problem.
- An empty document is an error, unless `JsonValidationOptions.AllowEmpty` is set. A byte-order mark at the start is skipped.
- The document can be any JSON value, not only an object or array. A schema can ask for one.
- The UTF-8 and UTF-16 functions give the same verdict on the same text. Positions differ, because they are in bytes or chars.
  There is one exception: with `StringLengthInInputUnits` the length limits of a schema count bytes or chars.
