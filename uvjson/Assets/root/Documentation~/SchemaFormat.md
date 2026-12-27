# Schema format

A schema is a text file with the extension `.uvjsonschema`. It looks like the JSON that it describes, with a tag in place of each value:

```
{
	"version": #string,
	"maxPlayers": #number(min: 2, max: 64),
	#optional "motd": #nullable #string(max: 200),
	"spawn": #ref(Point),
	"path": [ #ref(Point) ],
	"items": #unique(id) [ { "id": #number, "name": #string } ],
	#optional "corner": #anchor(Point) { "x": #decimal, "y": #decimal }
}
```

Unity compiles the file when it imports it. [Schema assets](SchemaAssets.md) are what it becomes, and
[Example.uvjsonschema](https://github.com/Saesentsessis/uvjson/blob/main/uvjson/Assets/Data/Example.uvjsonschema) uses most of what is
described here.

## Tags

| Tag | Accepts |
|---|---|
| [`#bool`](#values) | `true` or `false` |
| [`#string`](#strings) | A string that isn't empty |
| [`#number`](#numbers) | A whole number that fits in a `long`, or in a `ulong` if its limits say so |
| [`#decimal`](#numbers) | Any number that fits in a `double` |
| [`#any`](#values) | Any value, `null` too |
| [`#nullable`](#null) | What follows it, or `null` |
| [`[ ... ]`](#arrays) | An array, also an empty one, whose elements all match |
| [`#unique [ ... ]`](#unique-elements) | The same, and no two elements are equal |
| [`{ ... }`](#objects) | An object with exactly these keys |
| [`#optional`](#objects) | Before a key: it can be missing |
| [`#flexible { ... }`](#objects) | An object that can have other keys as well |
| [`#anchor(Name)`, `#ref(Name)`](#references) | A part with a name, and the same part again |

## The text

- A schema has one root, which can be any value. Text after it is an error.
- Tags are written in lower case, and without spaces after the `#`. Everywhere else, spaces and line breaks don't matter.
- Elements and keys are separated by commas as in JSON, without one after the last. There are no comments.
- A schema can be up to 64 levels deep, its root being the first. Documents can be deeper than their schema, through
  references and `#any`. For them, the [context](JsonValidationContext.md#limits) has a limit.
- Files are UTF-8, with or without a byte-order mark.

## Values

| Schema | Valid | Invalid |
|---|---|---|
| `#bool` | `true`, `false` | `"true"`, `1`, `null` |
| `#any` | `1`, `"a"`, `null`, `[1, "a", {}]` | `[1, x]`, `{"a": 1, "a": 2}` |

`#any` says nothing about the value, but it still has to be valid JSON, without [duplicate keys](#duplicate-keys).

## Strings

| Schema | Valid | Invalid |
|---|---|---|
| `#string` | `"a"`, `" "` | `""`, `5`, `null` |
| `#string(empty: true)` | `""`, `"a"` | `5` |
| `#string(min: 3, max: 5)` | `"abc"`, `"abcde"` | `"ab"`, `"abcdef"` |
| `#string(max: 5)` | `"a"` | `""`, `"abcdef"` |
| `#string(empty: true, max: 5)` | `""`, `"abcde"` | `"abcdef"` |

`min` and `max` limit the length. Both are included, either can be left out, and their order doesn't matter. `empty: true` can be combined with `max` but
not with `min`.

By default the length is what C#'s `string.Length` is after deserialization, whatever the encoding of the document. Pass one of the
[options](JsonValidationOptions.md) to count differently:

| Option | `\n` | `\u00e9` | An emoji |
|---|---|---|---|
| *default* | 1 | 1 | 2 |
| `StringLengthInCodePoints` | 1 | 1 | 1 |
| `StringLengthInInputUnits` (as written) | 2 | 6 | 4 in UTF-8, 2 in UTF-16 |

A string outside its limits fails with `StringLengthOutOfRange`, whose message has its length and the limit it breaks.

## Numbers

| Schema | Valid | Invalid |
|---|---|---|
| `#number` | `5`, `-3`, `9223372036854775807` | `5.0`, `1e2`, `"5"`, `9223372036854775808` |
| `#number(min: 0, max: 100)` | `0`, `100` | `-1`, `101` |
| `#number(min: 0, max: 18446744073709551615)` | `0`, `18446744073709551615` | `-1`, `18446744073709551616` |
| `#decimal` | `5`, `-0.25`, `1e2` | `"5"`, `1e400` |
| `#decimal(min: -1.5)` | `-1.5`, `1000` | `-1.51` |

- `min` and `max` are included, and either can be left out.
- A `max` above `9223372036854775807` makes it a `ulong`, up to `18446744073709551615`. It needs a `min` of 0 or more then.
- `#number` is for numbers written as whole ones. `5.0` and `1e2` have a fraction or an exponent and need `#decimal`.
- Decimals are compared as `double`. One that misses a limit by less than about 1 part in 10<sup>14</sup> passes, because rounding can cause that much.

## Null

| Schema | Valid | Invalid |
|---|---|---|
| `#nullable #string` | `"a"`, `null` | `""`, `5` |
| `#nullable [ #number ]` | `[1]`, `null` | `[null]` |
| `[ #nullable #number ]` | `[1, null]` | `null` |

`#nullable` can stand before any value except `#any`, which accepts `null` already. There is no `#null` tag.

It is about the value, and `#optional` about the key:

| Schema | Valid | Invalid |
|---|---|---|
| `{ "name": #nullable #string }` | `{"name": "a"}`, `{"name": null}` | `{}` |
| `{ #optional "name": #string }` | `{"name": "a"}`, `{}` | `{"name": null}` |
| `{ #optional "name": #nullable #string }` | `{"name": "a"}`, `{"name": null}`, `{}` | `{"name": 1}` |

## Arrays

| Schema | Valid | Invalid |
|---|---|---|
| `[ #number ]` | `[]`, `[1, 2]` | `[1, "a"]`, `{}` |
| `[ [ #bool ] ]` | `[[true], []]` | `[true]` |
| `[ #any ]` | `[1, "a", null, {}]` | `1` |

The brackets hold the schema of every element. For elements of different types, use `[ #any ]`.

### Unique elements

| Schema | Valid | Invalid |
|---|---|---|
| `#unique [ #number ]` | `[1, 2]`, `[]` | `[1, 2, 1]` |
| `#unique [ #decimal ]` | `[1.0, 1.5]` | `[1.0, 1.00]` |
| `#unique [ #string ]` | `["a", "A"]` | `["a", "\u0061"]` |
| `#unique [ #nullable #number ]` | `[1, null]` | `[null, null]` |
| `#unique(id) [ { "id": #number, "x": #bool } ]` | `[{"id": 1, "x": true}, {"id": 2, "x": true}]` | `[{"id": 1, "x": true}, {"id": 1, "x": false}]` |
| `#unique(id) [ #nullable { #optional "id": #nullable #number } ]` | `[{}, {}, null, null, {"id": null}]` | `[{"id": null}, {"id": null}]` |
| `#unique("item id") [ { "item id": #string } ]` | `[{"item id": "a"}, {"item id": "b"}]` | `[{"item id": "a"}, {"item id": "a"}]` |

- `#unique` goes right before the bracket. Elements are equal if they are after deserialization.
- It compares `#number`, `#decimal`, `#string` and `#bool`. Whole objects and arrays can't be compared, nor can `#any`.
- For an array of objects, name the key to compare. It has to be a key that the objects declare, with a number or a string as its value. Objects without the
  key, if it is optional, and elements that are `null` are never duplicates.
- The name needs quotes if it has anything but letters, digits, `_` and `-` in it. Between quotes it is written as in JSON.
- Two decimals with the same value but written differently, with more than 15 digits or a large exponent, can be taken for different ones.

## Objects

| Schema | Valid | Invalid |
|---|---|---|
| `{ "id": #number, "name": #string }` | `{"id": 1, "name": "a"}`, `{"name": "a", "id": 1}` | `{"id": 1}`, `{"id": 1, "name": "a", "x": 0}` |
| `{ "id": #number, #optional "name": #string }` | `{"id": 1}`, `{"id": 1, "name": "a"}` | `{"name": "a"}`, `{"id": 1, "name": 2}` |
| `#flexible { "id": #number }` | `{"id": 1}`, `{"x": [], "id": 1}` | `{"x": []}`, `{"id": "a"}` |
| `#flexible {}` | `{}`, `{"x": 1}` | `[]` |
| `{}` | `{}` | `{"x": 1}` |

Keys can come in any order. `#flexible` allows other keys, with any value, and those it declares still have to be there unless they are `#optional`.

### Keys

| Schema | Valid | Invalid |
|---|---|---|
| `{ "id": #number }` | `{"id": 1}`, `{"\u0069d": 1}` | `{"ID": 1}` |
| `{ "": #number, "a b": #number }` | `{"": 1, "a b": 2}` | `{"ab": 2}` |

A key can be any JSON string, and is compared after its escapes are decoded. Keys that only contain printable ASCII characters, and neither `"` nor
`\`, are matched fastest.

### Duplicate keys

A key that appears twice in an object is an error, whether the schema declares it or not, and also inside values that the schema says nothing about:

| Schema | Valid | Invalid |
|---|---|---|
| `{ "id": #number }` | `{"id": 1}` | `{"id": 1, "id": 1}` |
| `#flexible {}` | `{"a": 1, "b": 1}` | `{"a": 1, "a": 2}`, `{"a": {"b": 1, "b": 2}}` |

Without a schema it is valid JSON. [`RejectDuplicateKeys`](JsonValidationOptions.md) rejects it there too.

To find duplicates, validation has to remember undeclared keys and the elements of `#unique` arrays. The [context](JsonValidationContext.md#limits) has
room for 4,096 of them at a time by default.

## References

`#anchor(Name)` before a value gives it a name, and `#ref(Name)` stands for the same schema again, before or after the anchor:

```
{
	"from": #anchor(Point) { "x": #number, "y": #number },
	"to": #ref(Point),
	"via": #nullable #ref(Point)
}
```

- A name is everything between the brackets, spaces included, and upper and lower case matter. It must not have brackets or quotes in it.
- `#nullable #ref(Point)` accepts `null` only there, not wherever `Point` is used. `#nullable #anchor(Point) { ... }` gives the name to the object that
  can't be `null`, and `#anchor(Point) #nullable { ... }` to the one that can.
- A part can refer to itself. Give it a way to end:

| Schema | Valid | Invalid |
|---|---|---|
| `#anchor(Node) { "v": #number, #optional "next": #ref(Node) }` | `{"v": 1, "next": {"v": 2}}` | `{"v": 1, "next": {}}` |
| `#anchor(Node) { "v": #number, "next": #nullable #ref(Node) }` | `{"v": 1, "next": {"v": 2, "next": null}}` | `{"v": 1}` |

If no `#anchor` in the file has the name, it stands for another schema: select the file and assign a schema to the name in the Inspector. Files that refer to
each other in a circle are an error.

## Errors in a schema

A file with an error doesn't become a schema, and the Console says why, with the line and column. Some that are easy to make:

| Schema | Why it is an error |
|---|---|
| `{ "a": #bool, }` | There is no key after the comma |
| `[]` | The element has no schema. Use `[ #any ]`. |
| `{ "a": 5 }` | Only tags, arrays and objects can be values |
| `{ "a": #bool, "a": #number }` | The key is declared twice |
| `{ "a": #ref(Point), "b": #anchor(point) #bool }` | There is no `Point`, only a `point` |
| `#anchor(A) #ref(A)` | The name stands for nothing but itself |
| `#nullable #any` | `#any` accepts `null` already |
| `#null` | There is no such tag. Use `#nullable`. |
| `#string(min: 3, empty: true)` | An empty string is shorter than 3 |
| `#string(max: 0)` | Only `empty: true` allows a string without characters |
| `#number(min: 5, max: 4)` | No number is in the range |
| `#number(max: 9223372036854775808)` | A limit that only a `ulong` can hold needs a `min` of 0 or more |
| `#number(min: 0.5)` | The limits of `#number` are whole numbers |
| `#unique [ {} ]` | Objects can't be compared. Name a key. |
| `#unique(a.b) [ { "a.b": #number } ]` | The name needs quotes: `#unique("a.b")` |

All codes are on the page [JsonOperationError](JsonOperationError.md).
