<div align="center">
    <h1>Unity Validator for JSON</h1>

[![OpenUPM](https://img.shields.io/npm/v/com.saesentsessis.uvjson?label=OpenUPM&registry_uri=https://package.openupm.com&labelColor=333A41 'OpenUPM package')](https://openupm.com/packages/com.saesentsessis.uvjson/)
[![Unity Editor](https://img.shields.io/badge/Editor-X?style=flat&logo=unity&labelColor=333A41&color=2A2A2A 'Unity Editor supported')](https://unity.com/releases/editor/archive)
[![Unity Runtime](https://img.shields.io/badge/Runtime-X?style=flat&logo=unity&labelColor=333A41&color=2A2A2A 'Unity Runtime supported')](https://unity.com/releases/editor/archive)
[![Tests Passed](https://github.com/Saesentsessis/uvjson/actions/workflows/release.yml/badge.svg 'Tests Passed')](https://github.com/Saesentsessis/uvjson/actions/workflows/release.yml)<br/>
[![Releases](https://img.shields.io/github/release/Saesentsessis/uvjson.svg)](https://github.com/Saesentsessis/uvjson/releases)
[![Stars](https://img.shields.io/github/stars/Saesentsessis/uvjson 'Stars')](https://github.com/Saesentsessis/uvjson/stargazers)
[![License](https://img.shields.io/github/license/Saesentsessis/uvjson?label=License&labelColor=333A41)](https://github.com/Saesentsessis/uvjson/blob/main/LICENSE)

</div>

**UVJSON** tells you whether JSON is valid and whether it matches a schema, before you deserialize it. It is compiled with
Burst, allocates no managed memory and runs from the main thread or from jobs.

## The Problem & The Solution

Games read JSON they don't control: remote configs, backend responses, mods, edited save files. Most deserializers don't
complain when a field is missing. It keeps its default value, and the game goes on with a price of 0 or an empty list of maps,
until something breaks far from the cause.

You can check for that by hand after deserializing, field by field, or load the document into a tree first and pay for it with
garbage on the heap, that would cost you CPU cycles at some random frame.

UVJSON checks the raw text instead. You describe the document once, in a `.uvjsonschema` file that looks like the JSON itself:

```
{
	"version": #string(min: 1),
	"maxPlayers": #number(min: 1, max: 64),
	"dropRate": #decimal(min: 0, max: 1),
	"maps": [ #string ],
	#optional "event": { "name": #string, "active": #bool }
}
```

A document that doesn't match is rejected with the reason and its place, before any of it reaches your game. With
`"maxPlayers": 128` on its third line, you would get that:

```
Error while parsing number: Whole number must be less than or equal to 64. (3:16): 128
```

## Core Features

- **Strict JSON validation.** Follows RFC 8259, including UTF-8, surrogate pairs and escapes, and agrees with every
  required verdict of [JSONTestSuite](https://github.com/nst/JSONTestSuite).
- **Schema validation.** Types, required and optional keys, number and string length limits, nested objects and arrays,
  and parts reused by name, also across files.
- **Schemas from C# classes.** Mark a class that you read with `JsonUtility`, and its schema is made for you.
- **Fast on desktop and mobile.** SIMD code for AVX2, SSE and ARM64 NEON, with a scalar fallback everywhere else.
- **No garbage.** Works on bytes or chars you already have. Its only memory is a small native buffer that you can reuse.
- **UTF-8 and UTF-16.** Validate the bytes of a download or a C# `string` without converting either.
- **Many documents at once.** A batch goes to all worker threads, each document with its own schema.
- **Useful errors.** A code, a position, and a readable message with line and column.
- **Works in Burst jobs.** The same functions can be called from C# and from your own Burst code.

It doesn't deserialize: keep using the serializer you have, after the check.

Speed in GB/s, UTF-8, one thread:

| Input | Desktop (i5-11400F) | Xiaomi 11T | Xiaomi 15C |
|---|---|---|---|
| Records, valid JSON only | 3.0 | 1.8 | 0.6 |
| Records, against a schema | 1.8 | 1.2 | 0.4 |
| 5 KB remote config, valid JSON only | 1.6 | 0.9 | 0.3 |
| 5 KB remote config, against a schema | 0.8 | 0.5 | 0.2 |

At these speeds the 5 KB config takes about 6 µs on the desktop, 9 µs on the 11T and 28 µs on the 15C against its schema. The
phones were measured on their fastest core.

## Quick Start

1. [Install](#installation) the package.
2. Create a text file `RemoteConfig.uvjsonschema` (or any name that you like, ending with .uvjsonschema) anywhere under `Assets`, with the schema shown above.
   Unity imports it as a schema asset.
3. Reference the asset from a script and validate before you deserialize:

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

If you validate often, create the context once with `Allocator.Persistent`, keep it, and dispose it at the end. Don't create one per
document with `Allocator.Temp` on the main thread: Unity only takes that memory back when the frame ends, whatever you dispose,
and a context takes about 121 KB by default. Use **one** context **per thread**.

## Usage Guide

This is an overview. The [manual](https://github.com/Saesentsessis/uvjson/blob/main/uvjson/Assets/root/Documentation~/index.md) describes the
schema format, every public type, and every error code with an example.

### Validating

| To check | UTF-8 bytes | `string` or chars |
|---|---|---|
| that it is valid JSON | `JsonValidator.ValidateUtf8` | `JsonValidator.ValidateUtf16` |
| that it also matches a schema | `JsonValidator.ValidateSchemaUtf8` | `JsonValidator.ValidateSchemaUtf16` |

Without a schema, `new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, allocator)` is enough. The depth limit
rejects documents that nest deeper, the root being level 1.

`JsonOperationResult` has:

- `ErrorCode`: `JsonOperationError.None` if the document is valid. Only the first problem is reported.
- `CharacterIndex`: where it is, in bytes for UTF-8 and in chars for UTF-16.
- `TokenStart`, `TokenLength`, `GetToken(input)`: the whole faulty token, such as the number `128` or a string with its quotes. It's
  empty when no token is to blame, for example when the document ends too early.
- `ToString(input)`: the message with line, column and token, or `Success`. It takes the same input, to find them. Without
  the input, `ToString()` gives the index instead. `ToFixedString(input)` is the same without a managed allocation, and
  empty for a valid document.
- `ToString(input, schema)`: the same, and it names a missing required key, which only the schema knows:
  `Missing required key 'maxPlayers' and 2 more. (5:1)`. In code, use `GetMissingKey(schema)` and `MissingKeyCount`.
- `IsResourceError`: the call was the problem and not the document, such as a context that was never created, or a document
  nested deeper than the limit.

Messages contain a piece of the document (up to 64 characters of the token). If your logs must not have private data in them, pass
`showToken: false`; a single unexpected character is still shown.

### In a job

The functions can be called from Burst code. Keep the schema asset loaded until the job is done:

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

### Many documents at once

`JsonBatch` validates a list of documents on all worker threads. Each can have its own schema, or none:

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

Strings and byte arrays aren't copied but pinned until you dispose the batch, so don't forget to. `Add` also takes a `NativeArray<byte>`, which
you keep until the job is done. You don't need a context.

30 strings of 5 KB take 35-60% of the time on a Xiaomi 11T, and 55-60% on a Xiaomi 15C. It pays off from about 20 KB of JSON in all, but not for
thousands of tiny strings, which take as long to collect as to validate. A single large document isn't split.

### Schemas from C# classes

If you read the JSON with `JsonUtility`, you don't have to write the schema. Mark the class:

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

`JsonSchemas.For<ShopConfig>()` returns the same kind of view as `RuntimeSchema.AsView()` in the [Quick Start](#quick-start). You don't
dispose it. Call it on the main thread; the view can go to any job.

A document that passes is read by `JsonUtility` without losing or changing a value that the class has a field for, apart from the
rounding of `float` and `double`. `JsonUtility` itself doesn't report such problems: `2147483648` becomes `-2147483648` in an `int`, and `"x"` or
`true` become `0`.

- Every field has to be in the JSON, except with `[JsonOptional]`, and can't be `null`, except with `[JsonNullable]`. Unknown keys are allowed.
- Numbers have the limits of their type. `[JsonRange]` narrows them, and so do Unity's `[Range]` and `[Min]`.
- An enum is checked as a number of its underlying type. Values that it doesn't declare pass.
- A field that `JsonUtility` would skip, such as a `Dictionary`, `DateTime` or `int?`, is an error that names the field. `[NonSerialized]`
  leaves it out on purpose.
- Mark a generic type, or one you can't edit, on the assembly: `[assembly: JsonSchema(typeof(Document<ShopConfig>))]`.

`Window > Saesentsessis > uvjson > Schemas from C#` lists all marked types with their schemas, or with everything that keeps a type from
having one. It can also save a schema as a `.uvjsonschema` file, a copy that doesn't follow the class.

In the Editor, a schema is made when you first ask for it. A build makes those of all marked types and puts them into the player; an
error in one of them stops the build. `Tools > Saesentsessis > uvjson > Rebuild Schemas` checks all types without a build, and
`JsonSchemasMenu.Rebuild()` does the same in your CI. During a build there is a folder `Assets/uvjson.Generated`, which is deleted
afterwards. After a build that failed in batch mode it stays until the next one, so leave it out of version control.

Some things to know:

- A field inside `#if UNITY_EDITOR` is part of the schema, although the player's class doesn't have it. Mark it `[NonSerialized]` or
  `[JsonOptional]`.
- In JSON, a `Rect` and a `LayerMask` need `"serializedVersion": "2"`, as `JsonUtility` writes it. Without it, `JsonUtility` reads a `Rect` as
  zeros, so the schema requires it.
- `JsonUtility` stops after about 12 nested objects, which matters for a class with a list of itself. The schema doesn't check that.

### Schema format

A schema is JSON with a tag in place of each value. The most used ones:

| In the schema | Accepts |
|---|---|
| `#bool` | `true` or `false` |
| `#string`, `#string(min: 3, max: 32)` | a string that isn't empty, with a length within the limits |
| `#number`, `#number(min: 0, max: 100)` | a whole number that fits in a `long`, within the limits. With a `max` above that, one that fits in a `ulong` |
| `#decimal`, `#decimal(min: -1.5)` | any number that fits in a `double`, within the limits |
| `#any` | any value |
| `#nullable #string` | the same as what follows it, or `null` |
| `[ #number ]` | an array whose elements all match |
| `#unique [ #number ]`, `#unique(id) [ { "id": #number } ]` | the same without duplicates, objects being compared by a key |
| `{ "id": #number, #optional "name": #string }` | an object with these keys, in any order. `#optional` ones can be missing. |
| `#flexible { "id": #number }` | the same, with other keys allowed |
| `#anchor(Point) { "x": #number }`, `#ref(Point)` | a part with a name, and the same part again, also from another file |

With a schema, a key that appears twice in an object is always an error.

The [full specification](https://github.com/Saesentsessis/uvjson/blob/main/uvjson/Assets/root/Documentation~/SchemaFormat.md) has every rule, with
documents that pass and documents that don't.

### Sample: validation rules

To combine a schema with other checks, import the **Validation Rules** sample from the package's *Samples* tab in the Package Manager. It has lists
of rules that you pick in the Inspector, such as a maximum length and a schema, one list for UTF-8 and one for strings, and shows how to
write rules of your own.

### Optional: input prefetch

Define `UNITY_BURST_EXPERIMENTAL_PREFETCH_INTRINSIC` in *Project Settings > Player > Scripting Define Symbols*
to let validation prefetch its input 2 KB ahead. Burst keeps its prefetch intrinsic behind that define, so the
package can't enable it on its own. On an i5-11400F (AVX2) it made structural validation of large inputs 2-5%
faster and schema validation 0-3%; documents under 2 KB aren't affected.

## Requirements

- Unity **2022.3** or newer
- [`com.unity.collections`](https://docs.unity3d.com/Packages/com.unity.collections@latest) **2.1.4** or newer
- [`com.unity.burst`](https://docs.unity3d.com/Packages/com.unity.burst@latest) **1.8.25** or newer
- [`com.unity.mathematics`](https://docs.unity3d.com/Packages/com.unity.mathematics@latest) **1.2.6** or newer

## Installation

### Method 1: OpenUPM (Recommended)

You can install this package via the [OpenUPM](https://openupm.com/) CLI:

```bash
openupm add com.saesentsessis.uvjson
```

Or manually add the scoped registry to your `Packages/manifest.json`:

```json
{
  "dependencies": {
    "com.saesentsessis.uvjson": "0.1.1"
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

The package needs nothing else. To build schemas in the Inspector instead of writing `.uvjsonschema` files, import the
**Inspector Authoring** sample from the package's *Samples* tab in the Package Manager. A reference in such a schema can be another
one or a `.uvjsonschema` file; after changing what it refers to, press **R** next to *Runtime Schema* to compile it again. With
*auto refresh* on, the schema's own changes are compiled right away.

The sample has its own menu for picking a node's type. If
[`com.mackysoft.serializereference-extensions`](https://github.com/mackysoft/Unity-SerializeReferenceExtensions) **2.1.0** or newer is
installed as a package, it uses that one instead. You can add or remove it at any time: your schemas stay as they are.

### Method 2: Unity package installer

1. Download the latest `.unitypackage` from [GitHub Releases page](https://github.com/Saesentsessis/uvjson/releases).
    - _Direct Link:_ [Unity-Validator-for-JSON-Installer.unitypackage](https://github.com/Saesentsessis/uvjson/releases/download/0.1.1/Unity-Validator-for-JSON-Installer.unitypackage)
2. Import the downloaded package into your Unity project.
3. The installer will automatically configure OpenUPM in your `manifest.json` file and install the package dependencies.

### Method 3: Install via Git URL

In Unity, open *Window > Package Manager*, choose *+ > Add package from git URL...* and enter:

```
https://github.com/Saesentsessis/uvjson.git?path=/uvjson/Assets/root#0.1.1
```

The number after `#` is the release. The dependencies come from the Unity registry.

## ToDo List

- [ ] Schemas from C# classes: an analyzer that finds errors while you type, Newtonsoft and System.Text.Json.
- [ ] Lists of allowed values, also for enums.
- [ ] A schema compiler without recursion.
- [ ] Multithreaded schema validation of a single large document (low priority).

## License

Licensed under the [MIT License](./LICENSE).
