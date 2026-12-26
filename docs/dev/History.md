# Development history before 0.1.0

The detailed changelog that was kept until the first release, with its measurements. None of these states was ever published, so names and values
in it can differ from what the package has now.

## After the first prototype
### Added
- `JsonValidator`: Burst-compiled static entry points `ValidateUtf8`, `ValidateUtf16`, `ValidateSchemaUtf8` and
  `ValidateSchemaUtf16`, callable directly or from jobs, with span, string and `NativeReference` context overloads.
- `JsonValidationOptions` (flags), `JsonValidationContext` (caller-owned, reusable; holds the depth limit) and
  `JsonSchemaView` (from `NativeJsonSchema.AsView()`).
- Error codes `UnescapedControlCharacter`, `InvalidUtf8Sequence`, `LoneSurrogate` and `LoneSurrogateEscape`
  (`0x0404`-`0x0407`), each with the offending unit or code as metadata.
- String length limits: `#string(min: 3, max: 32)` in `.uvjsonschema` (either limit alone too), enforced by schema
  validation. A string outside them is `StringLengthOutOfRange` (`0x0408`, at its opening quote), whose message states
  the length and the limit it breaks. Limits that contradict each other, `min: 0`, and `min` together with `empty: true` are
  an error in the schema (`ConflictingStringLimits`, `0x080A`).
- `JsonValidationOptions.StringLengthInCodePoints` and `StringLengthInInputUnits` choose how strings are counted. The
  default is what C#'s `string.Length` is after deserialization, in both encodings. The schema validation jobs have
  an `Options` field for them.
- Error codes `InvalidContext`, `InvalidSchemaView` and `InvalidArguments`, and `JsonOperationResult.IsResourceError`
  for the usage and resource-limit range (`0x09xx`).
- Duplicate keys are an error in schema validation (`DuplicateObjectKey`), also those that the schema doesn't declare. Keys are
  compared after their escapes are decoded.
- `JsonValidationOptions.RejectDuplicateKeys`: the same without a schema, where duplicate keys are valid by default. The
  structural validation jobs have an `Options` field for it.
- `#unique [ ... ]` in a `.uvjsonschema`: an array of numbers, strings or booleans without equal elements, and
  `#unique(key) [ { ... } ]`: an array of objects that differ in the number or string of that key. A duplicate is
  `DuplicateArrayElement` (`0x0303`). `#unique` anywhere else is an error in the schema (`InvalidUniqueDeclaration`, `0x080B`, or
  `ValueIsNotAnArray`). It was accepted before, but nothing checked it.
- Schemas from C# types, as `JsonUtility` reads them: mark a class or struct with `[JsonSchema]`, or a closed generic type with
  `[assembly: JsonSchema(typeof(...))]`, and get the schema with `JsonSchemas.For<T>()`. `[JsonOptional]`, `[JsonNullable]`, `[JsonRange]`,
  `[JsonLength]` and `[JsonUnique]` describe the fields, and Unity's `[Range]` and `[Min]` count too. Builds put the schemas into the player.
- `Tools > Saesentsessis > uvjson > Rebuild Schemas` (in code: `JsonSchemasMenu.Rebuild()`) makes those schemas again and lists every error.
- `Window > Saesentsessis > uvjson > Schemas from C#` shows those schemas, coloured as in the Inspector, and their errors, and saves one as a
  `.uvjsonschema` file.
- `#nullable` in a `.uvjsonschema`, before any value: `null` is accepted too. `#nullable #ref(Name)` doesn't change what the name stands
  for. In front of `#any` or another `#nullable` it's an error in the schema (`InvalidNullableDeclaration`, `0x080C`).
- `#any` in a `.uvjsonschema`: any value, so `[ #any ]` is an array of any mix of types. Duplicate keys inside it are an error, as
  everywhere in schema validation.
- `JsonValidationContext.SeenCapacity`: how many undeclared keys and `#unique` elements a context can remember, 4,096 by default,
  set through `ForSchema` or a new constructor. More than that is `SeenCapacityExceeded` (`0x0905`).
- `JsonValidationContext.ForSchema` and scratch capacity for objects with more than 64 properties
  (`ScratchCapacityExceeded` when it is too small).
- Opt-in input prefetch: with the scripting define `UNITY_BURST_EXPERIMENTAL_PREFETCH_INTRINSIC` (Burst's gate for
  its prefetch intrinsic), validation prefetches the input 2 KB ahead: structural validation 2-5% faster and schema
  validation 0-3% on large inputs (i5-11400F, AVX2).
- The faulty token of an error: `JsonOperationResult.TokenStart`, `TokenLength` (which was always 0) and `GetToken(input)`, for
  validation and for schema files. Messages end with it, cut to 64 characters around the error: `(3:16): 128`. Pass
  `showToken: false` to `ToFixedString` or `ToString` to leave it out, because it is a piece of the document.
- `JsonOperationResult.ToString()`: `Success`, or the message with the index of the error. `ToString(input)` gives the line,
  column and token.
- `MissingRequiredFields` says which key is missing: `JsonOperationResult.GetMissingKey(schema)`, `MissingKeyCount`, and
  `ToString(input, schema)` / `ToFixedString(input, schema)`: `Missing required key 'maxPlayers' and 2 more.` Without the schema,
  messages give the number of missing keys.
- Inspector Authoring sample: arrays have `Unique Elements` and, for arrays of objects, `Unique Key`, the same as `#unique` and
  `#unique(key)`.
- Inspector Authoring sample: `Nullable` on every type and on references, and the type `JsonAnySchema`.
- Inspector Authoring sample: a reference can be a `.uvjsonschema` file, not only another Inspector schema.
- Inspector Authoring sample: `JsonSchemaDescriptorAsset.TryGetError`, shown in the Inspector, says why a schema can't be compiled.

### Changed
- Names share their text in schema and symbols assets: `Style` is stored as the end of `UseStyle`, and `UseStyle` and `StyleName` as
  `UseStyleName`. The property names of most real documents take 5-26% less room. `RuntimeJsonSchemaProperty.KeyOffset` can
  therefore be the same for different keys. `.uvjsonschema` files are imported again.
- Importing large schemas is faster: 13 ms instead of 34 for one of 1.8 MB, of which Unity needs 7 for any file of that size. Compiling a
  schema takes about a quarter of the time (i5-11400F).
- Symbols assets hold only the names in `#anchor` and `#ref`. Those of properties are in the schema. The importer always
  creates the asset if it is asked to, also for a schema without such names.
- The Inspector of a symbols asset shows the names of nodes and those of the schema's properties in lists that fold, below the text as it is stored.
- Inspectors of schemas and symbols show the asset's size, and unfolded how much of it each part takes (nodes, properties, names).
- The Inspectors of schemas build the preview text only after a compilation or an import, not on every event.
- Inspector Authoring sample: keys and limits apply on Enter or when the field loses the focus.
- Looking for duplicates among undeclared keys has a cost (i5-11400F, AVX2): schema validation is about 20-45% slower on
  documents that are mostly under a bare `#flexible {}`, whose keys were hardly read before, about 10% on a remote config with three
  such objects, and unchanged within a few percent where the schema declares the keys. It is lowest for objects that repeat the keys
  of an earlier one, which are compared with it instead of being hashed. Structural validation is unchanged.
- `MissingRequiredFields` is always reported at the object's `}`. It was one unit after it, unless the object was empty.
- `CharacterIndex` of a number outside its limits, an empty string and an undeclared key is the start of that token; it was just
  after it. For errors inside a token, the high 32 bits of `ErrorMetadata` are the distance from the token's start.
- Messages about an unexpected character show all of it, with its code: `'Ж' (U+0416)`. They showed one byte of it for UTF-8.
- Inspector authoring (`JsonSchemaDescriptorAsset`, `IJsonSchemaNode` and its node types, their drawers) moved to the
  **Inspector Authoring** sample, in the assembly `Saesentsessis.Json.Schema.Authoring`. The package no longer
  references `com.mackysoft.serializereference-extensions`; only the sample needs it. Assets made in the Inspector
  before this must be recreated, because Unity stores the node types' assembly name in them.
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
- Decimals checked against `#decimal` bounds are scaled by an exact power of ten (one correctly rounded multiplication
  or division) when the decimal exponent is within ±22, instead of `math.pow`: schema validation of records with
  bounded decimals is 13-18% faster (i5-11400F, AVX2), and such values are now correctly rounded.
- Blocks dense in structural characters (more than 16 in 64 code units with AVX2, 24 with SSE4.1) are turned into
  positions a byte of the bitmask at a time through a lookup table: on deeply nested input and on objects of short
  strings, the structural pass is 2-2.9× faster and validation 15-41% faster (i5-11400F, AVX2); other input is
  unchanged within measurement noise.
- ARM64 (Android, iOS): NEON now also runs the UTF-8 check, the escape check, the number scan and string length counting, which ran
  scalar code there, and classifies characters by table lookup. Measured on a Xiaomi 15C (Helio G81 Ultra) and a Xiaomi 11T
  (Dimensity 1200), fast and slow cores, UTF-8: text with escapes and non-ASCII characters 3.5-12 times faster, numbers 27-91%
  in structural validation, real documents 14-89%; documents under 128 code units unchanged.
- `#decimal` values are scanned with the digit bitmask and converted 8 digits at a time, instead of a digit at a time. Schema
  validation of long decimals is 61-83% faster on the desktop (i5-11400F, AVX2) and 15-77% on ARM64 (Xiaomi 15C and 11T; numbers
  of similar size), but 32-40% on the desktop where limits apply to numbers of very different sizes, some with exponents; of
  short ones like `12.34` 46-57% and 4-60%. Values of up to 19 digits are rounded once before the scaling, not at each digit.
- A key that isn't the one the schema's order predicts is found in a hash table of its object, built when the schema is loaded
  (`NativeJsonSchema` keeps it after the key text), instead of hashing the key and searching for it. Schema validation of records
  with shuffled keys is 17-24% faster on the desktop and 4-18% on ARM64, of objects with 40 shuffled keys 75-82% and 38-56%.
  Objects that are mostly undeclared keys are up to 16% slower on the 11T's fast core (Cortex-A78).
- Keys can be any JSON string, in schemas and in documents: `"level-1"`, `"1001"`, `""` or non-ASCII text. Before, a schema could
  only declare keys that look like C# identifiers, and a document with any other key failed with `InvalidValueToken`, even under
  `#flexible`. An undeclared key without `#flexible` is now always `InvalidObjectSchema`. A key that isn't a valid string fails with
  the string's own error.
- Keys are compared after their escapes are decoded: `"\u0069d"` is the key `"id"`. Declaring both in one object is an error.
- Documents under 128 code units first try the key that comes next in the schema: 15-33% faster with keys in the schema's order,
  10-12% slower with all of them out of order (desktop).
- Escape sequences are checked with one table lookup per byte (AVX2, and SSSE3 for SSE4 players) instead of a
  comparison per character class, inline: validation of escape-heavy text is 15-22% faster (i5-11400F, AVX2).
- The structural pass reads and classifies the next block before turning the current one into positions, so the two
  overlap: up to 10% faster on its own, and validation up to 9% faster (i5-11400F, AVX2).
- Schema validation tries the property after the last one matched before searching an object's properties, and
  compiled `.uvjsonschema` objects keep their properties in declaration order (required ones first; they were sorted
  by key hash), so documents whose keys follow the schema's order match each key with one comparison: schema
  validation of such records is 7-10% faster (i5-11400F, AVX2). The importer version is raised, so existing
  `.uvjsonschema` assets reimport.
- Numbers are scanned against a bitmask of the digits in the 32 code units where they start (AVX2, SSE2), so each
  run of digits is skipped at once instead of a unit at a time: structural validation of integer arrays is 74-91%
  faster and of decimals 58-89% (i5-11400F, AVX2). Within 32 units of the end of the input, and off x86, numbers
  are scanned as before.
- Compiled schemas store the text of their keys, and validation compares it, so keys are no longer matched by their
  32-bit hash alone. The key the schema expects next is compared before anything is hashed: schema validation of
  records whose keys follow the schema's order is 8-12% faster (i5-11400F, AVX2).
  - `RuntimeJsonSchemaProperty` is 16 bytes (key hash, node index, key offset, key length), and `NativeJsonSchema`,
    `JsonSchemaView` and the schema validation jobs have `Keys`. Code that fills a job itself must set it from the
    same schema.
  - `JsonSchemaDataBlob` has a new layout with a format version: data built by another version of the package is an
    error instead of a misread schema. Existing `.uvjsonschema` assets reimport; rebuild AssetBundles that hold them.
  - `JsonSchemaDataBlob` copies its data into native memory instead of pinning the managed array.
- `JsonUtils.SchemaToString` prints the keys without a symbols asset, and string length limits.

### Fixed
- Unity 2022.3 no longer reports two leaked allocations when the Editor quits after an error message was made.
- Messages about a duplicate `#anchor` or an unresolved `#ref` show its name. They showed two numbers.
- Importing a `.uvjsonschema` with more than 16 `#anchor`s, or more than 16 `#ref`s, wrote past a buffer: the import crashed or
  misbehaved.
- Names in a `.uvjsonschema` now belong to their file. An import failed when a file and one it refers to used the same `#anchor`
  or reference name, and could use an anchor of another file.
- A `#ref` within the last bytes of a file (`[#ref(A)]`) wasn't listed among the schema's references.
- A `.uvjsonschema` saved with a byte-order mark was rejected.
- A `.uvjsonschema` import that fails because of a referenced schema always says why, and reports every broken one: a missing file, an
  asset of another kind, a name with nothing assigned, or schemas that refer to each other.
- Schemas accepted text after the root value, `#anchor(` and `#ref(` that are never closed, an `#anchor` without a value, an empty text
  (outside the importer), number limits with `min` above `max`, the same limit given twice, and `#number(min: x)`. `#flexible{}` as a
  whole schema was rejected.
- An empty GUID among the references in a `.meta` file froze the Editor.
- The Inspector shows the `#anchor` names of a schema (it always showed `Anchor_<number>`), writes decimal limits with a point in every
  system language, and no longer puts a comma after an array's element.
- Compiling a schema reads only its text, without needing extra bytes after it.
- Compiling an object with thousands of keys took time quadratic in their number: 5000 keys now take 1.4 ms instead of 6.5 ms
  (i5-11400F).
- `JsonSchemaView` can be a field of a job (Unity refused its pointers).
- `#decimal` rejected numbers by the length of their exponent, not their value: `1e-1000` and `1e0001` failed, and `1e999` passed
  without limits. Now exactly the numbers too large for a `double` fail (`DecimalNumberIsOutOfBounds`), with or without limits, in
  documents and as limits in a schema.
- An undeclared key with the same 32-bit hash as a declared one passed as that key (`qutebzyb` for `email`).
- Importing a schema with more than 128 bytes of key and anchor names wrote past a freed buffer: the import could
  fail, or give a corrupted symbols asset.
- Compiling a schema from text (the `NativeJsonSchema` constructor) leaked one `TempJob` allocation.
- `JsonUtils.SchemaToString` with symbols misplaced the commas between optional properties.
- A `.uvjsonschema` that references others could validate against the wrong schema: when its root equalled a node the
  referenced schemas had already added, or was itself a `#ref`, another schema's root was used. The same happened to a
  referenced schema identical to an earlier one. Existing assets reimport.
- An object declaring the same key twice compiled into a schema that rejected every document, or ignored the second
  declaration; it is now an error (`DuplicatePropertyDeclaration`, `0x0809`).
- `#string(empty: false)` accepted empty strings.
- Inspector Authoring sample: a key that an object declares twice was accepted, and no document could match it if both were
  required. So were schemas that only refer back to themselves. Using such a schema now throws an `ArgumentException` that names the
  key and its object, or the schema.
- Inspector Authoring sample: after a change the *Runtime Schema* row disappeared, with its **R** button, and *auto refresh* never
  compiled anything. The row now stays, as *not compiled*, and *auto refresh* works.
- Inspector Authoring sample: the `Max` field of a number or string was drawn over the next property.
- Inspector Authoring sample: limits that a `.uvjsonschema` can't have (a minimum above the maximum, a decimal limit that isn't finite, a
  minimum length of 0 or together with `Can Be Empty`, a maximum length of 0 without it) are errors too. Assets that have them no
  longer compile.
- Inspector Authoring sample: ticking `Min Bound` on a decimal filled in about -2e-308 instead of the lowest decimal, so ordinary
  negative numbers were rejected. Assets made that way keep the wrong minimum: untick the option and tick it again.
- Inspector Authoring sample: ticking `Min Length` fills in 1 rather than 0, and `Min Length` and `Can Be Empty` switch each other off.
- Length limits set on a string node in the Inspector were ignored. Assets that have them now reject strings outside
  them.
- A `#ref` to an anchor that holds only another `#ref` accepted any value; it is now followed to the schema it leads to,
  or reported as unresolved when there is none.
- Installing the package without `com.mackysoft.serializereference-extensions`, or without its tests enabled, failed to
  compile. The benchmark component and its drawers are no longer part of the package.
- The package didn't compile on Unity 6.
- A zero with a large exponent (`0e999`) was scaled to NaN and passed any `#decimal` bound; it is now zero.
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

## The first prototype
### Added
- Burst-compiled JSON validation for UTF-8 and UTF-16 input (`ValidateJsonUtf8Job`, `ValidateJsonUtf16Job`).
- Burst-compiled JSON schema validation (`ValidateJsonSchemaUtf8Job`, `ValidateJsonSchemaUtf16Job`).
- `.uvjsonschema` format and its scripted importer: compiles a schema into a `JsonSchemaDataBlob`, with an optional
  symbols asset for diagnostics; schemas can reference each other through `#anchor` / `#ref`.
- Inspector-authored schemas (`JsonSchemaDescriptorAsset`).
- Validation rules `IsValidJson` and `IsValidJsonSchema`.
