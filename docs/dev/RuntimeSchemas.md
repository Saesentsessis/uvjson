# Schemas from text at runtime: design

Status, 2026-12-27: built for 0.2.0 (`NativeJsonSchema.Compile.cs`, tests: `TryCompileTests`). What was planned and how it ended is below.

## Goal

A player or a tool makes a schema from the text of a `.uvjsonschema`, without an asset and without the importer: limits that a server sends, schemas of mods, tests.

```csharp
if (NativeJsonSchema.TryCompile(text, Allocator.Persistent, out var schema, out var result) == false)
	Debug.LogError(result.ToString(text));

// schema.AsView() works like the view of any other schema
schema.Dispose();
```

What is there already: the compiler (`ParseJsonSchemaJob`) is in the runtime assembly, and `docs/dev/DeviceCheck` compiles 4,002 schemas from text on phones, with the same bytes and error
messages as on x64. `NativeJsonSchema`'s constructor for it is internal, throws an exception for a wrong schema, and wants the caller to bring the lists for nodes, properties, keys and names.

## Decided

- It goes into 0.2.0, after the README is reworded (the user, 2026-12-27).
- The name is `TryCompile` (the user).
- A lone surrogate in a `string` is an error, `LoneSurrogate`, without an option to replace it (the user): a document wouldn't have the same broken key.
- No limit on the text and no parameter for one; the manual advises to check the length of text from outside (the user).
- Managed code only, but on any thread. That needed two changes: the compiler starts through a Burst function instead of `IJob.Run`, which only the main thread may call, and its
  temporary lists use `Allocator.TempJob`, because `Allocator.Temp` doesn't exist on other threads.

## As it was built

- **Two overloads:** `ReadOnlySpan<byte>` with UTF-8, and `ReadOnlySpan<char>`, which a `string` converts to. The compiler reads UTF-8 only, so the second one converts the text into temporary
  native memory first. Positions and token lengths of an error have to be counted in chars again afterwards.
- **Errors come as a `JsonOperationResult`**, never as an exception. After a failure the schema is `default`.
- **The caller owns the schema and disposes it.** Schemas of assets belong to the asset and must not be disposed, so the manual has to say this where both are described.
- **`#ref` to another file is an error**, as an unknown name is today (`FoundUnresolvedReference`): there is no Inspector to assign it in.
- **No limit on the size of the text**, but the manual advises one for text from outside. Time grows with the size once the fixes below are in.
- The temporary lists take their first size from the length of the text.

## Fixes that came first

All three are in. Names are in `SchemaNameTable`, local ids in an array of `SchemaLocalId`.

| | Today | Change |
|---|---|---|
| Chains of references | `ResolveNodeIndex` follows a chain from the start for each reference: n^2. 16,000 names took 1.9 s. | Store the end of the chain for every id on the way. About 20 lines. |
| Names | Compared by 32 bits of FNV-1a only. The chance that two of 100 names have the same hash is about 1 in 860,000, of 1,000 names 1 in 8,600. Two anchors are then reported as duplicates, and a reference gets the wrong part without an error. | Compare the text, with a second `SchemaKeyTable` that has a block of its own. Replaces `AnchorHashToNodeIndexMap`, `LocalIdToAnchorHashMap` and `RefHashToByteRange`. The importer (aliases of its references) and the names asset use the hash too. About 150 lines. |
| `#nullable` before a reference to a `#unique` array | `GetOrAddNullable` searches all of `_uniqueArrays` for each: n^2. Found by reading, not timed. | Find the entry of the array directly, and only when the copy is new. |

- Hashes of names aren't a security problem: whoever writes the schema decides what it accepts. They are a problem of correctness.
- The stored format, the importer's version and the validators don't change. Schemas without such a mix-up compile to the same bytes: check it as in 2026-12-25, on random schemas against the compiler from before.
- Not covered: somebody can build keys that have the same 32-bit hash in `SchemaKeyTable`, which makes compiling slow (n^2 again). Limit the size of the text.

## Speed

i5-11400F, 2022.3 Editor, us, 0.1.1 and the new compiler (one run each, best of several):

| Text | Before | Now |
|---|---|---|
| README's schema, 186 B | 8.2 | 6.7 |
| `Example.uvjsonschema`, 1 KB | 10.8 | 9.3 |
| 400 fields, 14 KB | 36 | 34 |
| 40,000 fields, 1.5 MB | 3,660 | 3,610 |
| 3,000 anchors, 216 KB | 850 | 845 |
| Chain of 2,000 references | 17,600 | 188 |
| Chain of 16,000 references | 1,660,000 | 1,680 |
| 8,000 nullable copies of `#unique` arrays | 21,400 | 2,260 |

- How the compiler is started matters: a pointer to the job is 10-15% faster than `IJob.Run`, a `[NoAlias]` pointer or a local copy of the struct (all three the same). Not looked into further.
- 40,000 random schemas, half of them wrong: the same bytes as before for all that compile, and the same errors.

On the phones, both cores (2026-12-27, two runs): schemas of up to 1 KB 10-28% faster, 59 KB 5-10%, 590 KB 1.5-3% slower.

Not done: marking `#any`, the key tables and `JsonSchemaNeeds` at import instead of while loading (needs another stored format).

## Tests

- Both overloads against the importer's compiler, on the texts of `SchemaCompilerTests` and on random and damaged ones; positions in UTF-16 text with characters outside ASCII before the error.
- Text at a guard page, memory after a failure and after `Dispose`.
- Long chains, many names with equal hashes (`qutebzyb` and `email`), many nullable copies: within a time limit.
- On the phones through `docs/dev/DeviceCheck`, with the public method.

## Open questions

1. References to other schemas: a later overload that takes compiled schemas by name? Nobody has asked for it yet.
2. Callable from Burst code? Not for now.

## Faster validation, for a later release

Ideas from the same discussion, none started. MB/s of UTF-8 text on the 11T's fast core unless it says otherwise.

| Idea | Numbers so far |
|---|---|
| Decimals with limits: the whole part w decides alone if min <= w and w + 1 <= max (the other way round for negative numbers), without converting the number | 522 with limits, 880 without |
| `#unique` on long arrays of numbers | 198, against 888 for the JSON alone |
| `TwoStageMinimumLength` (128) measured on ARM | Only measured on a PC, before stage 1 got faster |
| Short strings | PC: 0.89 GB/s with a schema, 1.93 without |
| Records: the key and its colon in one comparison | PC: 1.79 GB/s with a schema, 3.11 without |
| Undeclared keys that never repeat | 576-657, against 1162 before duplicates were checked. No idea left but an option that turns the check off |
| Stage 1 | 64-97% of simdjson's AVX2 stage 1 on most inputs. Burst has no carry-less multiplication |
| One large document on several threads | Low priority (the user, 2026-12-24) |

Read `uvjson/Assets/Archive/README.md` before trying any of them.
