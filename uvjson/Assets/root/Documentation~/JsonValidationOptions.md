# JsonValidationOptions

`Saesentsessis.Json.Schema.Validation.JsonValidationOptions`, a flags enum. Combine values with `|`.

| Value | Effect | Used by |
|---|---|---|
| `None` | The defaults | |
| `AllowEmpty` | A document that is empty, or has only whitespace, is valid. | all functions |
| `RejectDuplicateKeys` | An object with the same key twice is an error. The JSON standard allows it. It is slower, because every key has to be compared. | `ValidateUtf8`, `ValidateUtf16`. With a schema it is always an error. |
| `StringLengthInCodePoints` | `#string(min, max)` counts Unicode code points: an emoji is 1. | `ValidateSchemaUtf8`, `ValidateSchemaUtf16` |
| `StringLengthInInputUnits` | `#string(min, max)` counts what stands between the quotes, as written: bytes or chars, escapes not decoded. | `ValidateSchemaUtf8`, `ValidateSchemaUtf16` |

Without one of the last two ([examples](SchemaFormat.md#strings)), a string has the length that `string.Length` gives after deserialization. Setting both is an error
(`InvalidArguments`).

```csharp
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;

public static class StrictCheck
{
	public static bool HasDuplicateKeys(string json)
	{
		var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Temp);

		JsonValidator.ValidateUtf16(json, JsonValidationOptions.RejectDuplicateKeys, ref context, out var result);
		context.Dispose();

		return result.ErrorCode == JsonOperationError.DuplicateObjectKey;
	}
}
```

For many documents, create the context once and keep it: see [its notes](JsonValidationContext.md#notes).
