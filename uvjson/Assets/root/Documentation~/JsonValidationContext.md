# JsonValidationContext

`Saesentsessis.Json.Schema.Validation.JsonValidationContext`, a struct with native memory. Validation works in it, and it sets the limits of what a
document can contain. Create one, use it for as many documents as you like, and dispose it.

```csharp
using System;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;

public sealed class MessageChecker : IDisposable
{
	private readonly JsonSchemaView _schema;
	private JsonValidationContext _context;

	public MessageChecker(in JsonSchemaView schema)
	{
		_schema = schema;
		_context = JsonValidationContext.ForSchema(schema, maxDepth: 16, Allocator.Persistent);
	}

	public JsonOperationResult Check(ReadOnlySpan<byte> utf8)
	{
		JsonValidator.ValidateSchemaUtf8(utf8, _schema, JsonValidationOptions.None, ref _context, out var result);
		return result;
	}

	public void Dispose() => _context.Dispose();
}
```

## Creating one

| | |
|---|---|
| `JsonValidationContext.ForSchema(schema, maxDepth, allocator, seenCapacity)` | For validation against a schema: with the memory that this schema needs, and no more. `seenCapacity` is optional. |
| `new JsonValidationContext(maxDepth, allocator)` | For validation without a schema, and for schemas whose objects have up to 64 keys |
| `new JsonValidationContext(maxDepth, scratchWords, allocator)` | With explicit scratch, to share one context between several schemas |
| `new JsonValidationContext(maxDepth, scratchWords, seenCapacity, allocator)` | With everything explicit |

A default context isn't created: validating with it fails with `InvalidContext`.

## Limits

| Property | What it limits | If a document needs more |
|---|---|---|
| `MaxDepth` | How deep values can be nested. The root is 1, and the elements of an array and the values of an object are one deeper than it. `DefaultMaxDepth` is 64. | `ScopeDepthLimitExceeded` |
| `ScratchWords` | Memory for objects that declare more than 64 keys (`PropertiesWithoutScratch`), in 64-bit words. `ScratchWordsFor(schema, maxDepth)` gives what a schema needs. | `ScratchCapacityExceeded` |
| `SeenCapacity` | How many undeclared keys and `#unique` elements can be remembered at once, to find duplicates. Each open object or array that needs it takes one more. `DefaultSeenCapacity` is 4096. | `SeenCapacityExceeded` |

These errors are about the context and not the document: `JsonOperationResult.IsResourceError` is true for them.

A small `MaxDepth` rejects nonsense early. The others only need attention for large documents: raise `seenCapacity` when an object can have
thousands of undeclared keys, or an array thousands of unique elements. Objects with the same keys as an earlier one, in the same order, usually take no
room.

## Memory

| Part | Size |
|---|---|
| Depth | 16 bytes for each level |
| Scratch | 8 bytes for each word |
| Seen values | about 30 bytes for each one, so 120 KB by default. 0 if `ForSchema` finds nothing in the schema that needs them, or with `seenCapacity: 0`. |

## Notes

- Use one context per thread, or per job that runs at the same time.
- Copies share the memory. Dispose only one of them, after the last use.
- Don't create a context for every document with `Allocator.Temp` on the main thread. Unity frees that memory when the frame ends, whatever
  you dispose before that.
- `IsCreated` is false for a default or disposed context. `Allocator` is the one it was created with.
