<div align="center">
    <h1>Unity Validator for JSON</h1>

[![OpenUPM](https://img.shields.io/npm/v/com.saesentsessis.uvjson?label=OpenUPM&registry_uri=https://package.openupm.com&labelColor=333A41 'OpenUPM package')](https://openupm.com/packages/com.saesentsessis.uvjson/)
[![Unity Editor](https://img.shields.io/badge/Editor-X?style=flat&logo=unity&labelColor=333A41&color=2A2A2A 'Unity Editor supported')](https://unity.com/releases/editor/archive)
[![Unity Runtime](https://img.shields.io/badge/Runtime-X?style=flat&logo=unity&labelColor=333A41&color=2A2A2A 'Unity Runtime supported')](https://unity.com/releases/editor/archive)
[![Tests Passed](https://github.com/Saesentsessis/uvjson/actions/workflows/release.yml/badge.svg 'Tests Passed')](https://github.com/Saesentsessis/uvjson/actions/workflows/release.yml)<br/>
[![Releases](https://img.shields.io/github/release/Saesentsessis/uvjson.svg)](https://github.com/Saesentsessis/uvjson/releases)
[![Stars](https://img.shields.io/github/stars/Saesentsessis/uvjson 'Stars')](https://github.com/Saesentsessis/uvjson/stargazers)
[![License](https://img.shields.io/github/license/Saesentsessis/uvjson?label=License&labelColor=333A41)](https://github.com/Saesentsessis/uvjson/blob/main/LICENSE)

![A schema next to a JSON document whose maxPlayers is 128, and the error message: whole number must be less than or equal to 64](https://raw.githubusercontent.com/Saesentsessis/uvjson/main/resources/images/Banner.png)

</div>

**UVJSON** tells you whether JSON is valid and whether it matches a schema, before you deserialize it. It is compiled with
Burst, allocates no managed memory and runs from the main thread or from jobs.

## Why validate before deserializing

Games read JSON that they don't control: remote configs, backend responses, mods, edited save files. Most deserializers don't
complain when a field is missing from the JSON. The field keeps its default value, and the game goes on with a price of 0 or an
empty list of maps, until something breaks far from the cause.

You can check every field by hand after deserializing. Or you can load the document into a tree first and check the tree, but the
tree is garbage on the heap, and collecting it later costs CPU time in some random frame.

UVJSON checks the raw text instead. You describe once what a valid document looks like, in a `.uvjsonschema` file that is written
much like the JSON itself:

```
{
	"version": #string(min: 1),
	"maxPlayers": #number(min: 1, max: 64),
	"dropRate": #decimal(min: 0, max: 1),
	"maps": [ #string ],
	#optional "event": { "name": #string, "active": #bool }
}
```

A document that doesn't match the schema is rejected before any of it reaches your game. The error says what is wrong and where.
For example, if line 3 of the document is `"maxPlayers": 128`, you get this message:

```
Error while parsing number: Whole number must be less than or equal to 64. (3:16): 128
```

## Core Features

- **Strict JSON validation.** UVJSON follows RFC 8259, including its rules for UTF-8, surrogate pairs and escapes. It passes every
  test of [JSONTestSuite](https://github.com/nst/JSONTestSuite) that has a required result.
- **Schema validation.** A schema can check the type of every value, required and optional keys, the range of numbers, the length of
  strings, and nested objects and arrays. You can give a part of a schema a name and use it again, also in other schema files.
- **Schemas from C# classes.** Mark a class that you fill with `JsonUtility`, and UVJSON makes the schema for it.
- **Schemas at runtime.** The game can make a schema from text while it runs, for example from text that your server sends. It doesn't
  need an asset or the Unity Editor for that.
- **Fast on desktop and mobile.** The hot code uses SIMD instructions on AVX2, SSE and ARM64 NEON. Every other platform runs plain
  scalar code with the same results.
- **No garbage.** Validation reads the bytes or chars that you already have and allocates no managed memory. It only needs a small
  native buffer, which you can reuse for the next document.
- **UTF-8 and UTF-16.** You can validate the bytes of a download or a C# `string` directly, without converting one to the other.
- **Many documents at once.** A batch is validated on all worker threads. Each document can have its own schema.
- **Useful errors.** Every error has a code, a position, and a readable message with line and column.
- **Works in Burst jobs.** You can call the same functions from normal C# and from your own Burst code.

UVJSON doesn't deserialize. After the check, read the document with the serializer that you already use.

## Performance

Speed in GB of UTF-8 text per second, on one thread:

| Document | Checked for | Desktop (i5-11400F) | Xiaomi 11T | Xiaomi 15C |
|---|---|---|---|---|
| Array of player records, 400 KB | valid JSON | 3.1 | 1.9 | 0.61 |
| Array of player records, 400 KB | valid JSON and schema | 1.8 | 1.2 | 0.41 |
| Remote config, 5 KB | valid JSON | 1.6 | 0.92 | 0.34 |
| Remote config, 5 KB | valid JSON and schema | 0.82 | 0.54 | 0.18 |

Checking the remote config against its schema takes about 6 µs on the desktop, 9 µs on the 11T and 26 µs on the 15C. The phones
were measured on their fastest core.

## Quick Start

1. [Install](#installation) the package.
2. Create a text file anywhere under `Assets`, for example `RemoteConfig.uvjsonschema`. You can choose any name, but it has to end
   with `.uvjsonschema`. Copy the schema from [the example above](#why-validate-before-deserializing) into it. Unity then imports
   the file as a schema asset.
3. Add the script below to a GameObject, assign the schema asset to its `Schema` field in the Inspector, and call `IsValid` before
   you deserialize:

```csharp
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using UnityEngine;

public class RemoteConfigCheck : MonoBehaviour
{
	[SerializeField] private JsonSchemaDescriptor schema;

	// For example UnityWebRequest's downloadHandler.data
	public bool IsValid(byte[] utf8)
	{
		var view = schema.RuntimeSchema.AsView();
		var context = JsonValidationContext.ForSchema(view, JsonValidationContext.DefaultMaxDepth, Allocator.Temp);

		JsonValidator.ValidateSchemaUtf8(utf8, view, JsonValidationOptions.None, ref context, out var result);
		context.Dispose();

		if (result.ErrorCode == JsonOperationError.None)
			return true;

		Debug.LogError(result.ToString(utf8, view));
		return false;
	}
}
```

The context is the native memory that validation works in. The script creates a new one on every call, which is fine for a check
now and then.

> [!TIP]
> If you validate often, create one context with `Allocator.Persistent`, use it for every document, and dispose it when you no
> longer need it. Avoid creating many contexts with `Allocator.Temp` on the main thread: Unity frees that memory only when the
> frame ends, even if you dispose the context earlier. A context for the schema above takes about 1 KB, but one for a schema with
> `#flexible`, `#any` or `#unique` can take about 121 KB.

> [!IMPORTANT]
> Only one thread can use a context at a time, so create **one** context **per thread**.

## Usage Guide

This guide is an overview. The [manual](https://github.com/Saesentsessis/uvjson/blob/main/uvjson/Assets/root/Documentation~/index.md)
describes the schema format, every public type, and every error code with an example.

### Validating

| To check that a document | UTF-8 bytes | `string` or chars |
|---|---|---|
| is valid JSON | `JsonValidator.ValidateUtf8` | `JsonValidator.ValidateUtf16` |
| is valid JSON and matches a schema | `JsonValidator.ValidateSchemaUtf8` | `JsonValidator.ValidateSchemaUtf16` |

Every call needs a context. If you validate without a schema, create it with
`new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, allocator)`. The first argument limits how deep values can be
nested: the root is level 1, and the default limit is 64. A document that goes deeper is rejected.

> [!NOTE]
> The examples pass `JsonValidationOptions.None`, which means the default rules.
> [Other options](https://github.com/Saesentsessis/uvjson/blob/main/uvjson/Assets/root/Documentation~/JsonValidationOptions.md) accept an
> empty document, reject duplicate keys when there is no schema, or change how the length of a string is counted.

Every call gives you a `JsonOperationResult`. Validation stops at the first problem, so the result describes only that one.

To find out what is wrong:

- `ErrorCode` is the kind of problem, or `JsonOperationError.None` if the document is valid.
- `CharacterIndex` is the position of the problem in the document, counted in bytes for UTF-8 and in chars for UTF-16.
- `GetToken(input)` returns the whole token that is wrong, such as the number `128`, or a string with its quotes. `TokenStart` and
  `TokenLength` give its position. The token is empty if none is to blame, for example when the document ends too early.
- `GetMissingKey(schema)` returns the first required key that is missing, and `MissingKeyCount` says how many are missing.
- `IsResourceError` is true if the call or its limits are the problem and not the content of the document. Examples are a context
  that was never created, or a document that is nested deeper than the limit.

To get a readable message:

- `ToString(input)` returns the message with line, column and token, or `Success` for a valid document. `input` is the document that
  you validated: the result itself doesn't store any text.
- `ToString(input, schema)` also names a missing key: `Missing required key 'maxPlayers' and 2 more. (5:1)`.
- `ToString()` is for when you no longer have the document. It gives the index instead of line and column.
- `ToFixedString(…)` returns the same messages without a managed allocation. For a valid document it is empty.

> [!WARNING]
> A message contains up to 64 characters of the document. If your logs must not contain private data, pass `showToken: false`. A
> single unexpected character is still shown.

### Schema format

A schema is written like the JSON that it describes, with a tag in place of each value. These are the most used forms:

| In the schema | Accepts |
|---|---|
| `#bool` | `true` or `false` |
| `#string` | a string that isn't empty |
| `#string(empty: true)` | any string, including an empty one |
| `#string(min: 3, max: 32)` | a string with a length from 3 to 32 |
| `#number` | a whole number that fits in a `long` |
| `#number(min: 0, max: 100)` | a whole number from 0 to 100 |
| `#decimal` | any number that fits in a `double`, with or without a fraction |
| `#decimal(min: -1.5)` | a number that is -1.5 or larger |
| `#any` | any value, including `null` |
| `#nullable #string` | what `#string` accepts, or `null` |
| `[ #number ]` | an array of whole numbers, which can be empty |
| `#unique [ #number ]` | an array of whole numbers in which no number appears twice |
| `#unique(id) [ { "id": #number } ]` | an array of objects in which no two have the same `id` |
| `{ "id": #number, "name": #string }` | an object with exactly these keys, in any order |
| `{ "id": #number, #optional "name": #string }` | an object in which the key `name` can be missing |
| `#flexible { "id": #number }` | an object with the key `id` and any other keys |
| `#anchor(Point) { "x": #number }` | the object, and names this part of the schema `Point` |
| `#ref(Point)` | what the part named `Point` accepts, in the same file or in another one |

> [!NOTE]
> For numbers that only fit in a `ulong`, set `min` to 0 or more and `max` above the largest `long`:
> `#number(min: 0, max: 18446744073709551615)`.

> [!IMPORTANT]
> An object that has the same key twice never matches a schema. Without a schema it counts as valid JSON, unless you pass
> `JsonValidationOptions.RejectDuplicateKeys`.

**Using a schema from another file:** write `#ref(Name)` without an `#anchor(Name)` in the same file. Then select the file in the
Project window and assign the other schema to that name under *Schema Dependencies* in the Inspector.

The [full specification](https://github.com/Saesentsessis/uvjson/blob/main/uvjson/Assets/root/Documentation~/SchemaFormat.md) has every
rule, with examples of documents that pass and documents that fail.

### Schemas from text at runtime

A schema doesn't have to be an asset. `NativeJsonSchema.TryCompile` makes one from text while the game runs, for example from limits that
your server sends, or for the files of a mod:

```csharp
if (NativeJsonSchema.TryCompile(schemaText, Allocator.Persistent, out var schema, out var error) == false)
	Debug.LogError(error.ToString(schemaText));
```

The text is UTF-8 or a `string`, in the same format as a `.uvjsonschema` file. Use `schema.AsView()` wherever the other examples use
`schema.RuntimeSchema.AsView()`.

> [!IMPORTANT]
> The schema is yours: call `schema.Dispose()` when you no longer need it.

### Schemas from C# classes

If you read the JSON with `JsonUtility`, you don't have to write a schema. Mark your class with `[JsonSchema]`, and UVJSON makes the
schema from its fields. Only the outermost class needs the attribute, so `ShopItem` below doesn't have it:

```csharp
using System;
using System.Collections.Generic;
using Saesentsessis.Json.Schema.Attributes;

[Serializable, JsonSchema]
public class ShopConfig
{
	public int version;
	[JsonRange(0, 100)] public int discountPercent;
	[JsonLength(min: 1)] public string currency;
	[JsonOptional, JsonNullable] public string banner;
	[JsonUnique("id")] public List<ShopItem> items;
}

[Serializable]
public class ShopItem
{
	public string id;
	public float price;
}
```

Get the schema with `JsonSchemas.For<ShopConfig>()`, from the namespace `Saesentsessis.Json.Schema.Authoring`. Use it wherever the
[Quick Start](#quick-start) uses `schema.RuntimeSchema.AsView()`. Call it on the main thread. You can pass the schema to any job, and
you don't have to dispose it.

If a document passes this check, `JsonUtility` reads every value that your class has a field for, without changing it. Only `float`
and `double` values can be rounded.

> [!WARNING]
> Without the check, `JsonUtility` changes values that don't fit and reports nothing. In an `int` field, `2147483648` becomes
> `-2147483648`, and `"x"` or `true` becomes `0`.

These rules apply to every field, unless you change them with an attribute:

| By default | To change it |
|---|---|
| The JSON must have a key for every field. | `[JsonOptional]`: the key can be missing. |
| The value can't be `null`. | `[JsonNullable]`: the value can be `null`. |
| A number must fit the type of its field. | `[JsonRange(0, 100)]`: only numbers from 0 to 100. Unity's `[Range]` and `[Min]` work too. |
| A string can have any length, and can be empty. | `[JsonLength(min: 1, max: 20)]`: only strings with 1 to 20 characters. |
| A list can contain the same value twice. | `[JsonUnique]`: every value only once. For a list of objects, `[JsonUnique("id")]` compares their `id`. |

The JSON can also have keys that your class has no field for. An enum field accepts any number that fits the enum's underlying type,
even one that the enum doesn't declare.

To make a schema for a generic type, or for a type that you can't edit, put the attribute on the assembly:
`[assembly: JsonSchema(typeof(Document<ShopConfig>))]`.

> [!IMPORTANT]
> If a class has a field that `JsonUtility` skips, such as a `Dictionary`, a `DateTime` or an `int?`, it gets no schema, only an
> error that names the field. Mark the field `[NonSerialized]` if you want to leave it out.

**When schemas are made**

- **In the Editor**, UVJSON makes a schema when you first ask for it.
- **In a build**, it makes the schemas of all marked types and puts them into the player. If a type has an error, the build stops. The
  player only has these schemas and can't make new ones.

**How to check your types without a build**

- The window `Window > Saesentsessis > uvjson > Schemas from C#` lists all marked types with their schemas or errors. You can also
  save a schema there as a `.uvjsonschema` file. That file is a copy and doesn't change when your class changes.

  ![The window: a list of marked types, one of them with an error, and the schema of ShopConfig in colour](https://raw.githubusercontent.com/Saesentsessis/uvjson/main/resources/images/SchemasFromCSharpWindow.png)

- The menu command `Tools > Saesentsessis > uvjson > Rebuild Schemas` makes all schemas again and logs the errors to the Console.
- In CI, call `JsonSchemasMenu.Rebuild()`. It does the same as the menu command, and returns `false` if a type has an error.

> [!TIP]
> Add `Assets/uvjson.Generated` to your `.gitignore`. The folder only exists during a build, but it can stay behind if a build fails
> in batch mode.

> [!CAUTION]
> **Three cases to watch out for:**
>
> - **Fields inside `#if UNITY_EDITOR`:** schemas are made in the Editor, so they require a key for such a field, even though the
>   class in the player doesn't have it. Mark the field `[JsonOptional]`, or `[NonSerialized]` to leave it out.
> - **`Rect` and `LayerMask`:** their JSON must contain `"serializedVersion": "2"`. `JsonUtility` always writes this key, but JSON from
>   other tools usually lacks it, and `JsonUtility` then reads a `Rect` as zeros.
> - **Classes that contain a list of themselves:** `JsonUtility` reads only about 12 levels of nested objects and drops everything
>   deeper. The schema doesn't check this, so such a document passes.

### In a job

To validate a document without blocking the main thread, schedule a job for it:

```csharp
var result = new NativeReference<JsonOperationResult>(Allocator.TempJob);
var handle = JsonValidator.ScheduleSchemaUtf8(bytes, schema.RuntimeSchema.AsView(), result);

// Do something else, then:
handle.Complete();
Debug.Log(result.Value.ToString(bytes));
result.Dispose();
```

The document can be a `NativeArray<byte>` or a `byte[]`, and with `ScheduleSchemaUtf16` a `string`. You don't need a context, because
the job makes its own.

> [!TIP]
> If the document only fills a part of a larger buffer, pass that part: `buffer.AsMemory(0, received)`. The same works for a `string`.

> [!NOTE]
> **What happens to the memory:** the document isn't copied. A `byte[]` or a `string` is pinned, so the garbage collector can't move
> it while the job reads it. A second small job releases it after the validation, even if you never call `Complete`. A `NativeArray`
> stays yours: dispose it only after the job is done. Don't change a `byte[]` or a `NativeArray` while the job is running,
> and don't give a rented array back before it is done.

You can also call the `JsonValidator` functions from your own Burst jobs. Give the schema to the job as a `JsonSchemaView`:

```csharp
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;

[BurstCompile]
public struct ValidateConfigJob : IJob
{
	[ReadOnly] public NativeArray<byte> Utf8;
	public JsonSchemaView Schema; // schema.RuntimeSchema.AsView()
	public NativeReference<JsonOperationResult> Result;

	public void Execute()
	{
		var context = JsonValidationContext.ForSchema(Schema, JsonValidationContext.DefaultMaxDepth, Allocator.Temp);

		JsonValidator.ValidateSchemaUtf8(Utf8.AsReadOnlySpan(), Schema, JsonValidationOptions.None, ref context,
			out var result);

		context.Dispose();
		Result.Value = result;
	}
}
```

> [!IMPORTANT]
> The schema view only points to the memory of the schema asset. Keep the asset loaded until the job is done. This applies to both
> ways.

### Many documents at once

`JsonBatch` validates a list of documents on all worker threads. Each document can have its own schema, or none:

```csharp
using System.Collections.Generic;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using UnityEngine;

public static class ConfigChecker
{
	public static void Check(IReadOnlyList<string> documents, JsonSchemaDescriptor schema)
	{
		using var batch = new JsonBatch(documents.Count, Allocator.TempJob);

		foreach (var json in documents)
			batch.Add(json, schema.RuntimeSchema.AsView());

		batch.Validate(); // or Schedule(), to do something else meanwhile

		for (var i = 0; i < documents.Count; i++)
		{
			if (batch.Results[i].ErrorCode != JsonOperationError.None)
				Debug.LogError(batch.Results[i].ToString(documents[i], schema.RuntimeSchema.AsView()));
		}
	}
}
```

> [!IMPORTANT]
> Always dispose the batch. It doesn't copy strings and byte arrays but pins them, and they stay pinned in memory until you call
> `Dispose` or `Clear`. A `NativeArray<byte>` that you add stays yours: dispose it only after the job is done.

You don't need a context, because every worker thread makes its own.

**When is a batch faster?** Roughly from 20 KB of JSON in total:

| 30 strings of 5 KB each | One after another | In a batch |
|---|---|---|
| Xiaomi 11T | about 160 µs | about 60 µs |
| Xiaomi 15C | about 440 µs | about 250 µs |

> [!TIP]
> A batch hardly helps with many tiny strings, because pinning one can take as long as validating it. A single document is never split
> between threads, so one large document doesn't get faster either. Measure with your own documents on your own devices first.

### Samples

Import the samples from the *Samples* tab of this package in the Package Manager.

**Validation Rules** combines a schema with other checks. You pick the rules for a document in the Inspector: a maximum length, a
schema, or rules that you write yourself. There is one type of list for UTF-8 bytes and one for strings. Start with the
`DocumentCheck` component, which shows how to use them.

**Inspector Authoring** lets you build a schema in the Inspector instead of writing a `.uvjsonschema` file. Create one with
*Assets > Create > Saesentsessis > uvjson > Schema Asset*. Parts of it can refer to other schemas, including `.uvjsonschema` files.

> [!NOTE]
> A schema asset keeps a compiled copy of the schemas that it refers to. If you change one of those, press **R** next to
> *Runtime Schema* to compile the asset again. Turn on *auto refresh* to compile the asset right after every change to the asset
> itself.

Both samples have their own menu for picking a type. *Inspector Authoring* uses the menu of
[`com.mackysoft.serializereference-extensions`](https://github.com/mackysoft/Unity-SerializeReferenceExtensions) instead if version
**2.1.0** or newer is installed. You can install or remove that package at any time without changing your schemas.

### Optional: input prefetch

Validation can ask the CPU to load the next part of a document into its cache early. On an i5-11400F, this made large documents 2-5%
faster without a schema and 0-3% faster with one. Documents under 2 KB don't change.

To turn it on, add `UNITY_BURST_EXPERIMENTAL_PREFETCH_INTRINSIC` to *Project Settings > Player > Scripting Define Symbols*. The
package can't do this for you, because Burst only offers this feature when your project defines the symbol.

## Requirements

- Unity **2022.3** or newer
- [`com.unity.collections`](https://docs.unity3d.com/Packages/com.unity.collections@latest) **2.1.4** or newer
- [`com.unity.burst`](https://docs.unity3d.com/Packages/com.unity.burst@latest) **1.8.25** or newer
- [`com.unity.mathematics`](https://docs.unity3d.com/Packages/com.unity.mathematics@latest) **1.2.6** or newer

Unity installs the three packages together with this one.

## Installation

### Method 1: OpenUPM (Recommended)

Install the package with the [OpenUPM](https://openupm.com/) CLI:

```bash
openupm add com.saesentsessis.uvjson
```

Or add the registry and the package to your `Packages/manifest.json` by hand:

```json
{
  "dependencies": {
    "com.saesentsessis.uvjson": "0.2.0"
  },
  "scopedRegistries": [
    {
      "name": "OpenUPM",
      "url": "https://package.openupm.com",
      "scopes": [
        "com.saesentsessis"
      ]
    }
  ]
}
```

### Method 2: Unity package installer

1. Download the latest `.unitypackage` from the [GitHub Releases page](https://github.com/Saesentsessis/uvjson/releases).
    - _Direct Link:_ [Unity-Validator-for-JSON-Installer.unitypackage](https://github.com/Saesentsessis/uvjson/releases/download/0.2.0/Unity-Validator-for-JSON-Installer.unitypackage)
2. Import the downloaded package into your Unity project.
3. The installer adds the OpenUPM registry to your `manifest.json` and installs the package with its dependencies.

### Method 3: Install via Git URL

In Unity, open *Window > Package Manager*, choose *+ > Add package from git URL...* and enter:

```
https://github.com/Saesentsessis/uvjson.git?path=/uvjson/Assets/root#0.2.0
```

The number after `#` is the version. Change it to install a different one.

## Upcoming Changes

Rough sketches, not commitments: anything here may change shape or not ship at all.

- [ ] **Errors while you type**: your code editor marks a field that a schema can't be made for, before you build.
- [ ] **More serializers**: schemas from C# classes that you read with Newtonsoft Json.NET or System.Text.Json.
- [ ] **Allowed values**: accept only certain strings or numbers, for example the values of an enum.
- [ ] **Inspector schemas that stay up to date**: a schema asset updates by itself when a schema that it refers to changes.
- [ ] **Several threads for one document**, so that very large documents are validated faster.
- [ ] **More performance work**, on phones first.

## License

Licensed under the [MIT License](./LICENSE).
