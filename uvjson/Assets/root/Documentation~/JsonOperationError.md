# JsonOperationError

`Saesentsessis.Json.Schema.Results.JsonOperationError`, an enum of 16 bits. The upper byte is the kind of error.

An example is a document, or a document against a schema. All examples are checked by the package's tests.

## 0x00: the whole document

| Code | Value | Meaning | Example |
|---|---|---|---|
| `None` | 0x0000 | The document is valid. | `{"a": 1}` |
| `EmptyStream` | 0x0001 | It is empty or has only whitespace. | ` ` |
| `TrailingGarbage` | 0x0003 | Something follows the root value. | `{} {}` |

## 0x01: values

| Code | Value | Meaning | Example |
|---|---|---|---|
| `UnexpectedEndWhileParsingValue` | 0x0100 | The document ends where a value should be, also in an array. | `{"a":` |
| `InvalidValueToken` | 0x0101 | No value starts with this character. | `{"a": ?}` |

## 0x02: objects

| Code | Value | Meaning | Example |
|---|---|---|---|
| `UnexpectedEndWhileParsingObject` | 0x0200 | The document ends inside an object. | `{"a": 1` |
| `UnexpectedEndWhileParsingKey` | 0x0201 | The document ends where a key should be. | `{"a": 1,` |
| `ExpectedObjectKey` | 0x0202 | Something else stands where a key should be. | `{a: 1}` |
| `ExpectedColon` | 0x0203 | There is no colon after a key. | `{"a" 1}` |
| `InvalidObjectContinuation` | 0x0204 | There is no comma or closing bracket after a value. | `{"a": 1 "b": 2}` |
| `MissingRequiredFields` | 0x0205 | A required key is missing. | `{}` against `{ "a": #number }` |
| `DuplicateObjectKey` | 0x0206 | A key occurs twice. Without a schema only with `RejectDuplicateKeys`. | `{"a": 1, "a": 2}` against `{ "a": #number }` |
| `UndeclaredObjectKey` | 0x0207 | The schema doesn't declare the key, and the object isn't `#flexible`. | `{"b": 1}` against `{ #optional "a": #number }` |

## 0x03: arrays

| Code | Value | Meaning | Example |
|---|---|---|---|
| `UnexpectedEndWhileParsingArray` | 0x0300 | The document ends right after an opening bracket. | `[` |
| `UnexpectedEndWhileParsingElement` | 0x0301 | The document ends after an element. | `[1` |
| `InvalidArrayContinuation` | 0x0302 | There is no comma or closing bracket after an element. | `[1 2]` |
| `DuplicateArrayElement` | 0x0303 | An element of a `#unique` array occurs twice. | `[1, 1]` against `#unique [ #number ]` |

## 0x04: strings

| Code | Value | Meaning | Example |
|---|---|---|---|
| `UnexpectedEndWhileParsingString` | 0x0400 | The document ends inside a string. | `"abc` |
| `InvalidEscapeCharacter` | 0x0401 | There is no such escape. | `"\x"` |
| `StringIsEmpty` | 0x0402 | The string is empty, and the schema doesn't allow that. | `""` against `#string` |
| `InvalidUnicodeEscapeCharacter` | 0x0403 | Four hex digits have to follow `\u`. | `"\u00g0"` |
| `UnescapedControlCharacter` | 0x0404 | A character below U+0020, such as a line break, has to be escaped. | |
| `InvalidUtf8Sequence` | 0x0405 | The bytes aren't valid UTF-8. | |
| `LoneSurrogate` | 0x0406 | Half of a surrogate pair in UTF-16, in a document or in the text of a schema for [TryCompile](NativeJsonSchema.md#schemas-from-text). | |
| `LoneSurrogateEscape` | 0x0407 | The same as an escape. | `"\ud800"` |
| `StringLengthOutOfRange` | 0x0408 | The string is shorter or longer than its limits. | `"abc"` against `#string(max: 2)` |

## 0x05: numbers

| Code | Value | Meaning | Example |
|---|---|---|---|
| `UnexpectedEndAfterMinus` | 0x0500 | The document ends after a minus. | `-` |
| `LeadingZero` | 0x0501 | A number can't start with a zero that more digits follow. | `01` |
| `InvalidIntegerPart` | 0x0502 | There is no digit after a minus. | `-a` |
| `MissingFractionDigits` | 0x0503 | There is no digit after the decimal point. | `1.` |
| `MissingExponentDigits` | 0x0504 | There is no digit in the exponent. | `1e` |
| `ExpectedWholeNumber` | 0x0506 | It has a fraction or an exponent, and the schema wants a `#number`. | `5.0` against `#number` |
| `WholeNumberIsOutOfBounds` | 0x0507 | It doesn't fit in a `long`, or in a `ulong` if the schema's limits need one. | `9223372036854775808` against `#number` |
| `WholeNumberIsTooSmall` | 0x0508 | It is below its limit. | `0` against `#number(min: 1)` |
| `WholeNumberIsTooLarge` | 0x0509 | It is above its limit. | `128` against `#number(max: 64)` |
| `DecimalNumberIsOutOfBounds` | 0x050A | It is too large for a `double`. | `1e999` against `#decimal` |
| `DecimalNumberIsTooSmall` | 0x050B | It is below its limit. | `-0.5` against `#decimal(min: 0)` |
| `DecimalNumberIsTooLarge` | 0x050C | It is above its limit. | `1.5` against `#decimal(max: 1)` |
| `UnsignedNumberIsTooSmall` | 0x050D | It is below its limit, and the schema's limits need a `ulong`. | `-1` against `#number(min: 0, max: 18446744073709551615)` |
| `UnsignedNumberIsTooLarge` | 0x050E | It is above its limit, and the schema's limits need a `ulong`. | `9223372036854775809` against `#number(min: 0, max: 9223372036854775808)` |

## 0x06: literals

| Code | Value | Meaning | Example |
|---|---|---|---|
| `InvalidLiteral` | 0x0600 | Not `true`, `false` or `null`, although it starts like one. | `[nul]` |
| `InvalidBooleanLiteral` | 0x0601 | The same where the schema wants a `#bool`. | `tru` against `#bool` |
| `InvalidNullLiteral` | 0x0602 | The same for the `null` of a `#nullable` value. | `nul` against `#nullable #bool` |

## 0x07: values of the wrong type

| Code | Value | Meaning | Example |
|---|---|---|---|
| `ValueIsNotAnObject` | 0x0701 | The schema wants an object. | `[]` against `{ "a": #number }` |
| `ValueIsNotAnArray` | 0x0702 | The schema wants an array. | `{}` against `[ #number ]` |
| `ValueIsNotAString` | 0x0703 | The schema wants a string. | `1` against `#string` |
| `ValueIsNotANumber` | 0x0704 | The schema wants a number. | `"1"` against `#number` |
| `ValueIsNotABoolean` | 0x0705 | The schema wants `true` or `false`. | `1` against `#bool` |

## 0x07 and 0x08: errors in a schema

Only the import of a `.uvjsonschema` file gives these, in the Console, and also some of the codes above.

| Code | Value | Meaning | Schema |
|---|---|---|---|
| `FoundUnresolvedReference` | 0x0707 | Nothing has the name of a `#ref`. | `#ref(Nothing)` |
| `UnexpectedEndWhileParsingDeclaration` | 0x0800 | The file ends inside a tag. | `#string(` |
| `InvalidDeclaration` | 0x0801 | There is no such tag. | `#text` |
| `InvalidAnchorDeclaration` | 0x0802 | An `#anchor` without a name | `#anchor() #bool` |
| `InvalidDecimalDeclaration` | 0x0803 | An error in the brackets of `#decimal` | `#decimal(low: 1)` |
| `InvalidNumberDeclaration` | 0x0804 | An error in the brackets of `#number` | `#number(low: 1)` |
| `InvalidReferenceDeclaration` | 0x0805 | A `#ref` without a name | `#ref()` |
| `InvalidStringDeclaration` | 0x0806 | An error in the brackets of `#string` | `#string(low: 1)` |
| `InvalidOptionalDeclaration` | 0x0807 | Only `#optional` can stand before a key. | `{ #maybe "a": #bool }` |
| `DuplicateAnchorDeclaration` | 0x0808 | Two `#anchor`s have the same name. | `{ "a": #anchor(A) #bool, "b": #anchor(A) #bool }` |
| `DuplicatePropertyDeclaration` | 0x0809 | An object declares a key twice. | `{ "a": #bool, "a": #bool }` |
| `ConflictingStringLimits` | 0x080A | The limits of a string contradict each other. | `#string(min: 3, max: 2)` |
| `InvalidUniqueDeclaration` | 0x080B | `#unique` before something that can't be compared | `#unique [ {} ]` |
| `InvalidNullableDeclaration` | 0x080C | `#nullable` before something that accepts `null` already | `#nullable #any` |

## 0x09: the call or its limits

`JsonOperationResult.IsResourceError` is true for these. They say nothing about the document.

| Code | Value | Meaning |
|---|---|---|
| `ScopeDepthLimitExceeded` | 0x0900 | The document is nested deeper than the context's `MaxDepth`. |
| `InvalidContext` | 0x0901 | The [context](JsonValidationContext.md) isn't created. |
| `InvalidSchemaView` | 0x0902 | The [view](NativeJsonSchema.md#jsonschemaview) isn't created, or its schema couldn't be loaded. |
| `InvalidArguments` | 0x0903 | The length is negative, there is no data although it isn't 0, or two options exclude each other. |
| `ScratchCapacityExceeded` | 0x0904 | The context has too little scratch for an object with more than 64 declared keys. Create it with `ForSchema`. |
| `SeenCapacityExceeded` | 0x0905 | More undeclared keys or unique elements than the context's `SeenCapacity` |

## Reserved

`InvalidRootToken`, `StreamOutOfRange`, `InvalidExponentPart` and `UnsupportedOperation` are never the result of this version's validation.

## Metadata

What `JsonOperationResult.ErrorMetadata` holds depends on the code:

| Code | Metadata |
|---|---|
| `WholeNumberIsTooSmall`, `WholeNumberIsTooLarge` | The limit as a `long` |
| `UnsignedNumberIsTooSmall`, `UnsignedNumberIsTooLarge` | The limit as a `ulong` |
| `DecimalNumberIsTooSmall`, `DecimalNumberIsTooLarge` | The bits of the limit as a `double` |
| `StringLengthOutOfRange` | The length in the upper 32 bits, the limit in the lower ones |
| `MissingRequiredFields` | How many keys are missing in the upper 32 bits, the index of the first one in the schema's properties in the lower ones. Use `MissingKeyCount` and `GetMissingKey`. |
| `ScopeDepthLimitExceeded`, `SeenCapacityExceeded` | The limit, in the lower 32 bits |
| `ScratchCapacityExceeded` | The words that are needed, in the lower 32 bits |
| `InvalidValueToken`, `ExpectedObjectKey`, `ExpectedColon`, `InvalidObjectContinuation`, `InvalidArrayContinuation`, and the errors 0x0401 and 0x0403 to 0x0407 | The character or byte that was found, in the lower 32 bits |

Where only the lower 32 bits are used, the upper ones are the distance from `TokenStart` to `CharacterIndex`.
