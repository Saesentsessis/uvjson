# JsonValidator

`Saesentsessis.Json.Schema.Validation.JsonValidator`, a static class.

| Function | Checks |
|---|---|
| `ValidateUtf8` | that UTF-8 bytes are valid JSON |
| `ValidateUtf16` | the same for a `string` or chars |
| `ValidateSchemaUtf8` | that UTF-8 bytes are valid JSON that matches a schema |
| `ValidateSchemaUtf16` | the same for a `string` or chars |
| `ScheduleUtf8`, `ScheduleUtf16` | that a document is valid JSON, [in a job](#in-a-job) |
| `ScheduleSchemaUtf8`, `ScheduleSchemaUtf16` | that a document is valid JSON that matches a schema, [in a job](#in-a-job) |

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

## In a job

The `Schedule` functions check one document on a worker thread and return a `JobHandle`. You need no unsafe code and no context:

```csharp
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using Unity.Jobs;

public sealed class DownloadCheck
{
	private NativeReference<JsonOperationResult> _result;
	private JobHandle _job;

	public void Begin(byte[] utf8, in JsonSchemaView schema)
	{
		_result = new NativeReference<JsonOperationResult>(Allocator.Persistent);
		_job = JsonValidator.ScheduleSchemaUtf8(utf8, schema, _result);
	}

	// For example in Update
	public bool IsDone => _job.IsCompleted;

	public bool End()
	{
		_job.Complete();
		var isValid = _result.Value.ErrorCode == JsonOperationError.None;
		_result.Dispose();

		return isValid;
	}
}
```

| Parameter | |
|---|---|
| The document | UTF-8: a `NativeArray<byte>`, a `byte[]` or a `ReadOnlyMemory<byte>`. UTF-16: a `string`, a `char[]` or a `ReadOnlyMemory<char>` |
| `in JsonSchemaView schema` | Only for the schema functions. The schema has to be there until the job is done. |
| `NativeReference<JsonOperationResult> result` | Gets the verdict. It is yours: dispose it after the job. |
| `options` | Optional: [switches](JsonValidationOptions.md) |
| `maxDepth`, `seenCapacity` | Optional: the [limits](JsonValidationContext.md#limits) of the context that the job makes for itself |
| `dependsOn` | Optional: a job that has to be done first |

### Part of an array or string

If the document is only a part of a larger buffer, pass that part with `AsMemory`. The rest isn't read:

```csharp
using System;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using Unity.Jobs;

public static class BufferCheck
{
	/// <param name="buffer">Can be larger than the document. Don't use it for anything else until the job is done.</param>
	/// <param name="received">How many bytes of it are the document.</param>
	public static JobHandle Begin(byte[] buffer, int received, NativeReference<JsonOperationResult> result)
	{
		return JsonValidator.ScheduleUtf8(buffer.AsMemory(0, received), result);
	}
}
```

### What happens to the memory

The document is never copied.

- **`byte[]` and `string`:** the function pins the object, which means that the garbage collector can't move or collect it. A second small job releases
  it after the validation. The `JobHandle` that you get is the one of this second job. Both start right away and run even if you never call `Complete`. Don't
  change a `byte[]` until the job is done.
- **`ReadOnlyMemory`:** the whole array or `string` that it is a part of is pinned in the same way. If you rented the array, for example from `ArrayPool`, give
  it back only after the job is done. Memory of your own `MemoryManager` is pinned with its `Pin`, and released from a worker thread.
- **`NativeArray<byte>`:** the array stays yours. Dispose or change it only after the job is done. In the Editor, Unity throws an exception if you do it
  earlier.
- **Spans** can't be scheduled, because nobody can keep their memory in place after the call returns. Use `AsMemory` instead of `AsSpan`, or the `Validate`
  functions.

> [!TIP]
> A job costs a few microseconds before it starts. For a document of a few KB, calling the `Validate` function directly is often just as good. Measure with
> your own documents on your own devices first.

Schedule jobs on the main thread, as everywhere in Unity. For many documents use [JsonBatch](JsonBatch.md).

## Notes

- The functions are compiled with Burst and can be called from C# and from your own Burst code, on any thread. A context can only be
  used by one thread at a time. Only the `Schedule` functions are for the main thread alone.
- They allocate nothing, and don't throw because of the document.
- Validation stops at the first problem.
- An empty document is an error, unless `JsonValidationOptions.AllowEmpty` is set. A byte-order mark at the start is skipped.
- The document can be any JSON value, not only an object or array. A schema can ask for one.
- The UTF-8 and UTF-16 functions give the same verdict on the same text. Positions differ, because they are in bytes or chars.
  There is one exception: with `StringLengthInInputUnits` the length limits of a schema count bytes or chars.
