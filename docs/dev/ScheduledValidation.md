# Validating one document in a job without unsafe code: design

Status, 2026-12-27: the design is decided (the user) and built for 0.2.0, see [Status](#status).

The ready-made jobs (`ValidateJsonUtf8Job` and the others) take pointers, so whoever uses them needs *Allow 'unsafe' code*. The user asked for methods that start them from a `NativeArray`, and
perhaps from spans and managed arrays, and who would pin the memory of managed ones: "Should we do that, and, along with a JobHandle, return a GCHandle?"

## Decided

```csharp
JobHandle handle = JsonValidator.ScheduleSchemaUtf8(bytes, schema, result);
```

`result` is a `NativeReference<JsonOperationResult>` of the caller. Options, the depth limit and `dependsOn` are optional. The job makes its own context with `Allocator.Temp`, as the batch does, so there is no context to own.

| Input | Who keeps the memory in place |
|---|---|
| `NativeArray<byte>` | The caller. The job has the array itself as a field, not a pointer, so that Unity's safety system reports an array that is disposed or written to too early. |
| `byte[]`, `string` | The method pins it, and a second small job (without Burst) after the validation frees the pin. The `JobHandle` returned is that of the second job. |
| `ReadOnlyMemory<byte>`, `ReadOnlyMemory<char>` (the user, 2026-12-27; also takes a `char[]`) | As for arrays and strings: `MemoryMarshal.TryGetString` / `TryGetArray` find the object, all of it is pinned. Memory of a `MemoryManager` is pinned by itself; its `MemoryHandle` is boxed behind the `GCHandle`, because it has a reference as a field. |
| `Span`, `ReadOnlySpan` | Nobody can (a job can't have a span as a field, CS8345, and nothing safe finds its object): a span can't be pinned longer than the method runs, and may be on the stack. No overload. `JsonValidator.ValidateUtf8(span, ...)` runs on the calling thread, in Burst already. |

- **No `GCHandle` for the caller.** Freeing it too early lets the garbage collector move or reuse the memory under the job, and nothing reports that. Never freeing it keeps the array forever.
- **The manual and the README say what happens to the memory** (the user): that a `byte[]` or a `string` is pinned, not copied, and that a second job releases it.
- A `byte[]` must not be changed until the job is done. Nothing can check that; strings can't change.

## Pinning or copying (measured, don't measure again)

| | Xiaomi 11T | Xiaomi 15C |
|---|---|---|
| Pin and free, any size | 0.09 us | 0.2-0.35 us |
| Copy 5,000 characters (10 KB) into a new `TempJob` array | 0.9-1.4 us | 0.9-1.4 us, 2.3-2.6 for 500 of them |

Fast cores, 2026-12-26. Copying only wins for texts of up to a few hundred characters. 8 texts of 1 MB take as long to copy as to validate in one job, and the copy is made on the calling thread.

On the i5-11400F (2022.3.62f3 Editor, Mono, 2026-12-27, prototype), median us of the scheduling call / until the job was done:

| JSON | Pin, second job frees it | Copy, freed by the job | `JsonBatch` with one document |
|---|---|---|---|
| 57 B | 1.4 / 4.3 | 1.3 / 2.8 | 3.6 / 6.3 |
| 5 KB | 1.5 / 9.4 | 1.5 / 8.3 | 3.6 / 10.2 |
| 100 KB | 1.6 / 96 | 5.4 / 97 | 3.6 / 97 |
| 1 MB | 2.7 / 936 | 42 / 992 | 4.9 / 935 |
| 10 MB | 9.4 / 9514 | 771 / 10185 | 18 / 9296 |

- So the second job costs about 1 to 1.5 us, none of it in the call.
- 20,000 documents in a row used the same handle again each time, so every pin was freed; 4,113 of them on a worker thread.
- A job with the `NativeArray` as a field throws in the Editor when the array is disposed while it runs.

## Status

Built for 0.2.0: `JsonValidator.Schedule.cs`, jobs in `Runtime/Jobs/` (`ValidateArrayJob`, `ValidatePinnedJob`, one of each with a schema, `ReleasePinJob`), tests in `ScheduleTests`.
`docs/dev/DeviceCheck/ScheduleCheck.cs` checks on phones that pinned documents are released.

Under IL2CPP the second job releases the pins: of 20,000 strings of 40 KB, half of them as `ReadOnlyMemory`, 2 (15C) and 4 (11T) were still there after a collection. Medians, us, UTF-16 against `#any`, 2026-12-27:

| Characters | 11T: the call | until done | directly | 15C: the call | until done | directly |
|---|---|---|---|---|---|---|
| 63 | 2.4-2.9 | 4.8-6.2 | 0.5 | 11 | 15 | 1.8 |
| 5,000 | 2.4-2.8 | 22 | 17 | 8.4 | 60 | 43 |
| 100,000 | 3-6 | 283-332 | 282-326 | 18 | 850 | 807 |
| 1,000,000 | 13 | 2,870 | 2,905 | 61 | 8,280 | 8,144 |

Two jobs per input instead of one, because Unity doesn't schedule a job whose schema view isn't assigned.
