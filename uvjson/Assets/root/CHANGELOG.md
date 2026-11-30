# Changelog

All notable changes to this package are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this package adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]
### Added
- `JsonValidator`: Burst-compiled static entry points `ValidateUtf8`, `ValidateUtf16`, `ValidateSchemaUtf8` and
  `ValidateSchemaUtf16`, callable directly or from jobs, with span, string and `NativeReference` context overloads.
- `JsonValidationOptions` (flags), `JsonValidationContext` (caller-owned, reusable; holds the depth limit) and
  `JsonSchemaView` (from `NativeJsonSchema.AsView()`).
- Error codes `UnescapedControlCharacter`, `InvalidUtf8Sequence`, `LoneSurrogate` and `LoneSurrogateEscape`
  (`0x0404`-`0x0407`), each with the offending unit or code as metadata.
- Error codes `InvalidContext`, `InvalidSchemaView` and `InvalidArguments`, and `JsonOperationResult.IsResourceError`
  for the usage and resource-limit range (`0x09xx`).
- Duplicate keys are an error in schema validation (`DuplicateObjectKey`) for the properties a schema declares.
- `JsonValidationContext.ForSchema` and scratch capacity for objects with more than 64 properties
  (`ScratchCapacityExceeded` when it is too small).

### Changed
- **RFC 8259 strictness** (validation verdicts change): raw control characters (below U+0020) inside strings, ill-formed
  UTF-8 (overlong forms, encoded surrogates, values above U+10FFFF, truncated sequences), unpaired UTF-16 surrogates and
  unpaired surrogate escapes (`\uD800` without a following `\uDC00`-`\uDFFF`) are rejected; any value may be the root
  (`1`, `"x"`, `true`); a byte-order mark at the start (UTF-8 `EF BB BF`, UTF-16 `U+FEFF`) is skipped, with positions
  still counted from the start of the input. JSONTestSuite now passes completely.
- Minimum `com.unity.burst` raised to 1.8.25 (earlier 1.8 versions can hang compiling recursive methods marked
  `AggressiveInlining`).
- `ScopeDepthLimitExceeded` moved from `0x0004` to `0x0900`.
- The depth limit is the deepest accepted value, counting the root as 1: the default of 64 now accepts 64 levels
  (it accepted 63), and the structural validators count the root value like the schema validators do.
- The validation jobs are thin wrappers over `JsonValidator` and take the caller's `JsonValidationContext` as the
  `Context` field.
- Schema validation no longer allocates per object: object properties are tracked in a bitset.
- One generic implementation now validates both UTF-8 and UTF-16 input. Measured on an i5-11400F (AVX2):
  schema validation is 7-45% faster, and structural validation is up to 65% faster (about the same on integer arrays
  and on UTF-16 strings).
- Validation runs in two stages: a SIMD pass finds the structural characters 64 code units at a time (UTF-16 narrowed
  to bytes first) and checks UTF-8, surrogates, control characters and escapes, and a non-recursive pass walks the
  structure, with the open objects and arrays on an explicit stack. Only strings the SIMD pass flags go through the
  character-by-character scan. Inputs under 128 code units keep the single-pass validators, which are faster there.
  Measured on an i5-11400F (AVX2) against the previous, less strict validator:
  - Structural UTF-8: 3.8× faster on deeply nested input, 2.7× on strings with escapes, 30-80% on object- and
    text-heavy input, and about the same on numbers.
  - Structural UTF-16: 3.9× faster on deeply nested input, 3.1× on strings with escapes, 30% to 2.8× on object- and
    text-heavy input, and about the same on numbers.
  - Schema UTF-8: 3.3× faster on deeply nested input, 2.6× on strings with escapes, 45% on non-ASCII text, 10-15% on
    object-heavy input, and about the same on typical records and numbers.
- `JsonValidationContext` constructors also allocate a depth stack of `MaxDepth` × 16 bytes, which the validators use
  instead of recursion.

### Fixed
- Burst compilation for Windows players without AVX2 (the default SSE2 and SSE4 targets, and AVX) and for Android
  (ARMv8) failed in number parsing and symbol search: AVX2 and SSE2 helpers lacked their own instruction-set checks.
- The NEON paths were never used on Android: they required the Armv8.2 extensions, which a standard ARMv8 build
  doesn't target.
- Errors that report a character (`ExpectedObjectKey`, `ExpectedColon`, the continuation errors, the escape errors)
  stored it as the token length instead of the metadata, so their messages showed `'\0'`.
- UTF-8 schema validation parsed whole numbers, skipped strings, compared literals and hashed keys as UTF-16.
- Whole numbers: an over-read near the end of the input, `9223372036854775808` accepted, and `-x` accepted as a number.
- `ExpectedColon` at the end of the input read past the buffer.
- Schema validation read past the end of the input when a string was cut off after escape sequences.
- A job reusing a result kept a stale error: success is now always written.
- A bare `#number`, `#string` or `#decimal` at the very end of a schema was rejected.

## [0.1.0] - Unreleased
### Added
- Burst-compiled JSON validation for UTF-8 and UTF-16 input (`ValidateJsonUtf8Job`, `ValidateJsonUtf16Job`).
- Burst-compiled JSON schema validation (`ValidateJsonSchemaUtf8Job`, `ValidateJsonSchemaUtf16Job`).
- `.uvjsonschema` format and its scripted importer: compiles a schema into a `JsonSchemaDataBlob`, with an optional
  symbols asset for diagnostics; schemas can reference each other through `#anchor` / `#ref`.
- Inspector-authored schemas (`JsonSchemaDescriptorAsset`).
- Validation rules `IsValidJson` and `IsValidJsonSchema`.
