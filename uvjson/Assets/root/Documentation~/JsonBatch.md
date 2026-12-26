# JsonBatch and JsonPayload

Namespace `Saesentsessis.Json.Schema.Validation`.

## JsonBatch

A struct with native memory that validates many documents at once, on all worker threads. Add them, validate, read the results, and dispose
it.

```csharp
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

public sealed class SaveChecker : MonoBehaviour
{
	[SerializeField] private JsonSchemaDescriptor playerSchema;
	[SerializeField] private JsonSchemaDescriptor worldSchema;

	private JsonBatch _batch;
	private JobHandle _job;

	public void Begin(string player, string world, byte[] settings)
	{
		_batch = new JsonBatch(3, Allocator.Persistent);
		_batch.Add(player, playerSchema.RuntimeSchema.AsView());
		_batch.Add(world, worldSchema.RuntimeSchema.AsView());
		_batch.Add(settings); // only has to be valid JSON
		_job = _batch.Schedule();
	}

	private void Update()
	{
		if (_batch.IsCreated == false || _job.IsCompleted == false)
			return;

		_job.Complete();

		for (var i = 0; i < _batch.Length; i++)
			Debug.Log($"{i}: {_batch.Results[i].ErrorCode}");

		_batch.Dispose();
	}

	private void OnDestroy() => _batch.Dispose();
}
```

| | |
|---|---|
| `new JsonBatch(capacity, allocator, options, maxDepth, seenCapacity)` | `capacity` is the number of documents to make room for; more can be added. The [options](JsonValidationOptions.md) and the [limits](JsonValidationContext.md#limits) are optional, and apply to each document. A limit of 0 stands for the default. |
| `Add(json)`, `Add(json, schema)` | Adds a `string`, a `byte[]` or a `NativeArray<byte>` with UTF-8, and returns its index. Without a schema, the document only has to be valid JSON. Null is an empty document, which is an error unless `AllowEmpty` is set. |
| `Add(payload)` | Adds a [JsonPayload](#jsonpayload) |
| `Schedule(dependsOn)` | Starts a job and returns its handle. Complete it before you read the results. Adding more waits for it. |
| `Validate()` | Validates and waits. With less than 16 KB in all, it stays on the calling thread, which is faster then. |
| `Results` | The [results](JsonOperationResult.md), by the index that `Add` returned |
| `Length`, `IsCreated` | How many documents there are, and whether the batch was created |
| `Clear()` | Empties the batch, to use it again |
| `Dispose()` | Frees the batch. Does nothing for a default or disposed one. |

### Memory

- **Strings and byte arrays** are pinned and not copied. `Clear` and `Dispose` wait for the job and then release them. Without either, they stay in memory
  until the game ends.
- **Native memory and schemas** are yours: keep them until the job is complete. In the Editor, starting a batch throws if a schema or a `NativeArray` of
  it is already gone, but nothing notices if you dispose one while the job runs.
- **Contexts** aren't needed: every thread makes its own, with room for its documents.
- **Managed memory** isn't allocated.
- Copies of a batch are the same batch. Dispose one of them.

### Speed

A document is never split between threads, so a batch takes at least as long as its largest document. Starting the threads takes a few
microseconds, which pays off from about 20 KB of JSON in all.

Pinning a string or a byte array takes 0.1 to 0.3 µs on a phone, whatever its size. That is about as long as validating 100 characters, so
strings of that size gain nothing in a batch. Text in native memory isn't pinned.

## JsonPayload

One document of a batch, for [ValidateJsonBatchJob](ValidationJobs.md#validatejsonbatchjob) or `JsonBatch.Add`. It points at the text and doesn't own it.

| | |
|---|---|
| `new JsonPayload(utf8)`, `new JsonPayload(utf8, schema)` | From a `NativeArray<byte>` or its `ReadOnly`, such as `DownloadHandler.nativeData` |
| `new JsonPayload(pointer, length)`, `new JsonPayload(pointer, length, schema)` | From a `byte*` to UTF-8 or a `ushort*` to UTF-16. The length is in bytes or chars. |
| `Length`, `IsUtf16`, `HasSchema` | What it was made from |

A payload with a schema that isn't created, because its asset failed to import for example, fails with `InvalidSchemaView`. It is never
validated without the schema instead.
