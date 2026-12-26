# JsonOperationResult

`Saesentsessis.Json.Schema.Results.JsonOperationResult`, a readonly struct of 16 bytes. It describes the first problem in a document.

```csharp
using System.Text;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using UnityEngine;

public static class ResultExample
{
	public static void Log(string json)
	{
		var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Temp);

		JsonValidator.ValidateUtf16(json, JsonValidationOptions.None, ref context, out var result);
		context.Dispose();

		if (result.ErrorCode == JsonOperationError.None)
			return;

		// For example: Error while parsing array: Found invalid symbol '2' (U+0032), expected ',' or ']'. (1:4)
		Debug.LogError(result.ToString(json));
		Debug.Log($"{result.ErrorCode} at {result.CharacterIndex}, token \"{result.GetToken(json).ToString()}\"");
	}
}
```

For many documents, create the context once and keep it: see [its notes](JsonValidationContext.md#notes).

## Fields and properties

| | |
|---|---|
| `ErrorCode` | [What is wrong](JsonOperationError.md). `JsonOperationError.None` means that the document is valid. |
| `IsResourceError` | The call or its limits are the problem and not the document. |
| `CharacterIndex` | Where the problem is, in bytes for UTF-8 and in chars for UTF-16. Inside a string or a number it is the exact place. |
| `TokenStart`, `TokenLength` | The whole faulty token, such as a string with its quotes. The length is 0 if no token is to blame, for example when the document ends too early. 65535 means "at least", so prefer `GetToken`. |
| `ErrorMetadata` | More about the error, see [the table of codes](JsonOperationError.md#metadata). The messages and the methods below already use it. |
| `MissingKeyCount` | How many required keys an object lacks, for `MissingRequiredFields`. Otherwise 0. |
| `Succeeded` | Static: the result of a valid document. |

## Methods

| | |
|---|---|
| `GetToken(input)` | The faulty token as a slice of the input |
| `GetMissingKey(schema)` | The first required key that is missing, as UTF-8, for `MissingRequiredFields`. Otherwise empty. The span is valid as long as the schema is. |
| `ToString(input, showToken)` | The message with line, column and token, or `Success` |
| `ToString(input, schema, showToken)` | The same, and it names a missing key |
| `ToString()` | The message with the index only, or `Success` |
| `ToFixedString(…)` | The same messages as a `FixedString512Bytes`, without a managed allocation. Empty for a valid document. |

`input` is the document that was validated, in the same encoding, as a span; `ToFixedString` also takes a pointer and a length.
`showToken: false` leaves the token out, for logs that mustn't have a piece of the document in them. Up to 64 characters of the token are
shown, around the problem. A single unexpected character is always shown.

Make messages on the main thread. The result itself can come from a job.
