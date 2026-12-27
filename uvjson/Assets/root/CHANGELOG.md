# Changelog

All notable changes to this package are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this package adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Changed
- The README has a banner and a picture of the *Schemas from C#* window.

## [0.2.0] - 2026-12-27

### Added
- `NativeJsonSchema.TryCompile`: makes a schema from UTF-8 or UTF-16 text while the game runs, without an asset. Errors in the text come back as a
  `JsonOperationResult`.
- `JsonValidator.ScheduleUtf8`, `ScheduleUtf16`, `ScheduleSchemaUtf8` and `ScheduleSchemaUtf16`: validate a `NativeArray<byte>`, an array, a `string` or a part of
  one (`ReadOnlyMemory`) in a job, without unsafe code. Arrays and strings aren't copied but pinned, and released by a second job.
- Whole numbers up to the `ulong` limit: `#number(min: 0, max: 18446744073709551615)`. A `max` above `9223372036854775807` was an error before. The same
  in the *Inspector Authoring* sample ("Unsigned"), and `[JsonRange]` takes `ulong` limits.
- `RuntimeJsonSchemaNode.IsUnsigned`, `MinULong` and `MaxULong`, and the error codes `UnsignedNumberIsTooSmall` and `UnsignedNumberIsTooLarge`.

### Changed
- Schemas made from C# types accept every value of a `ulong` field. They rejected those above `9223372036854775807`.
- Whole numbers with limits, such as every `int` field of a schema made from a C# type, are checked faster: UTF-8 text up to twice as fast on a PC, and
  mostly by 15 to 35% on phones.
- `RuntimeJsonSchemaNode.MinLong` and `MaxLong` are the smallest and the largest `long` if the limit isn't set. They were whatever the schema's compiler left there, mostly 0.
- Schemas in which many references lead to other references are compiled much faster: 16,000 in a row took 1.7 s on a PC, now 2 ms.
- The README: easier to read, with more examples of schemas.
- The stored form of compiled schemas. Unity imports the schemas in a project again by itself; an AssetBundle with schemas has to be built again.

### Fixed
- Two different names in the `#anchor`s and `#ref`s of a schema could be taken for the same one, which is very unlikely (for 100 names 1 in about
  860,000). They were told apart by a 32-bit hash; now by their text.

## [0.1.1] - 2026-12-27

### Fixed
- The installer (`.unitypackage`) did nothing in projects without the Unity Test Framework: it came with its own tests, which don't compile there.
- The installer added OpenUPM a second time if the project already had it under another name, for example the one in this package's README. Unity then
  loaded no packages at all. It now uses the registry that is there.
- Samples *Validation Rules* and *Inspector Authoring*: if a `[SerializeReference]` list held the same object twice, which Unity does for "+" and
  "Duplicate Array Element", the `[SubclassPicker]` of a field inside that object copied its value on every redraw and kept marking the asset as changed.

## [0.1.0] - 2026-12-26
The first release.

### Added
- `JsonValidator`: checks that UTF-8 or UTF-16 JSON is valid (RFC 8259), and optionally that it matches a schema. Compiled with Burst, without
  managed allocations, from C#, jobs or your own Burst code. SIMD paths for AVX2, SSE and ARM64 NEON.
- `.uvjsonschema` files, a compact schema format that looks like the JSON it describes: types, required and optional keys, limits of numbers and
  string lengths, `#nullable`, `#any`, `#unique` arrays, `#flexible` objects, and parts shared by name with `#anchor` and `#ref`, also between files.
- Schemas from C# classes that `JsonUtility` reads: `[JsonSchema]` and `JsonSchemas.For<T>()`, with attributes for optional and nullable fields,
  ranges, lengths and unique lists. Builds include the schemas of all marked types.
- `JsonOperationResult`: an error code, the position, the faulty token, and a message with line and column.
- `JsonValidationContext`: reusable memory with limits for the depth and size of documents, and `JsonValidationOptions`.
- `JsonBatch` and `ValidateJsonBatchJob`: validate many documents on all worker threads, each with its own schema.
- Ready-made jobs for one document: `ValidateJsonUtf8Job`, `ValidateJsonUtf16Job`, `ValidateJsonSchemaUtf8Job` and `ValidateJsonSchemaUtf16Job`.
- Editor: Inspectors for imported schemas, the window *Schemas from C#*, and the command *Rebuild Schemas*.
- Sample *Inspector Authoring*: build schemas in the Inspector instead of writing them.
- Sample *Validation Rules*: lists of checks for UTF-8 documents and for strings, picked in the Inspector, and rules of your own.
