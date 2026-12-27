# Validation jobs

Namespace `Saesentsessis.Json.Schema.Jobs`. They call [JsonValidator](JsonValidator.md) and nothing else, so write your own job if you want
to do more in it, as shown in the [README](https://github.com/Saesentsessis/uvjson#in-a-job).

> [!TIP]
> To validate one document in a job, use the [Schedule functions](JsonValidator.md#in-a-job) of `JsonValidator`. They need no unsafe code. The jobs for one
> document on this page take pointers, for text that isn't in an array or a `string`, or if you want to use one context for several jobs in a row.

For many documents see [ValidateJsonBatchJob](#validatejsonbatchjob), or [JsonBatch](JsonBatch.md), which needs less code. The others validate one
document:

| Job | Function |
|---|---|
| `ValidateJsonUtf8Job` | `JsonValidator.ValidateUtf8` |
| `ValidateJsonUtf16Job` | `JsonValidator.ValidateUtf16` |
| `ValidateJsonSchemaUtf8Job` | `JsonValidator.ValidateSchemaUtf8` |
| `ValidateJsonSchemaUtf16Job` | `JsonValidator.ValidateSchemaUtf16` |

```csharp
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Jobs;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

public static class JobExample
{
	// Needs "Allow 'unsafe' code"
	public static unsafe JsonOperationResult Validate(NativeArray<byte> utf8, JsonSchemaDescriptor descriptor)
	{
		var schema = descriptor.RuntimeSchema.AsView();
		var result = new NativeReference<JsonOperationResult>(Allocator.TempJob);
		var context = JsonValidationContext.ForSchema(schema, JsonValidationContext.DefaultMaxDepth, Allocator.TempJob);

		var job = new ValidateJsonSchemaUtf8Job
		{
			DataPtr = (byte*)utf8.GetUnsafeReadOnlyPtr(),
			Length = utf8.Length,
			Schema = schema,
			Context = context,
			Result = result
		};

		// Do something else before Complete() in a real project
		job.Schedule().Complete();

		var value = result.Value;
		context.Dispose();
		result.Dispose();

		return value;
	}
}
```

## Fields of the jobs for one document

| Field | |
|---|---|
| `DataPtr`, `Length` | The document: bytes for UTF-8, chars for UTF-16. It has to stay in place until the job is done. |
| `Result` | Where the result goes |
| `Context` | One for each job that runs at the same time. It is yours to dispose, after the job. |
| `Options` | [JsonValidationOptions](JsonValidationOptions.md) |
| `Schema` | Schema jobs only: the [view](NativeJsonSchema.md#jsonschemaview) of the schema, which has to outlive the job. The Editor checks that. |

## ValidateJsonBatchJob

Validates many documents on all worker threads. `Schedule()` picks how many a thread gets at a time from their size; `Run()` validates them all on
the calling thread.

| Field | |
|---|---|
| `Payloads` | The documents, as [JsonPayload](JsonBatch.md#jsonpayload), each with its own schema or none |
| `Results` | As long as `Payloads`: the result of `Payloads[i]` goes to `Results[i]` |
| `Options` | [JsonValidationOptions](JsonValidationOptions.md), for all documents |
| `MaxDepth`, `SeenCapacity` | The limits of [JsonValidationContext](JsonValidationContext.md#limits), for each document. 0 stands for the defaults. |

It has no `Context`: every thread makes its own. It is an `IJobParallelForBatch`, so `ScheduleParallel(length, batchSize, dependency)` from
`Unity.Jobs` works too, if you want to pick the batch size.

```csharp
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Jobs;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;

public static class BatchJobExample
{
	public static bool AreValid(NativeArray<byte> settings, in JsonSchemaView settingsSchema, NativeArray<byte> save)
	{
		var payloads = new NativeArray<JsonPayload>(2, Allocator.TempJob);
		var results = new NativeArray<JsonOperationResult>(2, Allocator.TempJob);
		payloads[0] = new JsonPayload(settings, settingsSchema);
		payloads[1] = new JsonPayload(save); // only has to be valid JSON

		new ValidateJsonBatchJob { Payloads = payloads, Results = results }.Schedule().Complete();

		var areValid = results[0].ErrorCode == JsonOperationError.None && results[1].ErrorCode == JsonOperationError.None;
		payloads.Dispose();
		results.Dispose();

		return areValid;
	}
}
```
