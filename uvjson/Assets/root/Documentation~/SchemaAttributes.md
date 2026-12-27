# Schema attributes

Namespace `Saesentsessis.Json.Schema.Attributes`. They describe what the JSON of a class or struct has to look like, for [JsonSchemas](JsonSchemas.md).

| Attribute | On | Meaning |
|---|---|---|
| `[JsonSchema]` | a class or struct | Makes a schema for it. Only the outermost type needs it. |
| `[assembly: JsonSchema(typeof(T))]` | an assembly | The same for a closed generic type, or a type you can't edit |
| `[JsonOptional]` | a field | Its key can be missing. |
| `[JsonNullable]` | a field | Its value can be `null`. On a list this is about the list, not its elements. |
| `[JsonRange(min, max)]` | a number, or a list of numbers | Limits, both included, as `long`, `ulong` or `double` |
| `[JsonLength(min, max)]` | a string, or a list of strings | Limits of the length, both included. Either can be left out: `[JsonLength(min: 1)]`. |
| `[JsonUnique]` | a list of numbers, strings or bools | No two elements are equal. |
| `[JsonUnique("id")]` | a list of objects | No two elements have the same value in this field, a number or a string. |

```csharp
using System;
using System.Collections.Generic;
using Saesentsessis.Json.Schema.Attributes;
using UnityEngine;

[assembly: JsonSchema(typeof(Page<Quest>))]

[Serializable]
public class Page<T>
{
	public int number;
	public List<T> entries;
}

[Serializable]
public class Quest
{
	[JsonLength(min: 1, max: 40)] public string title;
	[JsonOptional, JsonNullable] public string hint;
	[JsonRange(0.0, 1.0)] public float difficulty;
	[Min(0)] public int reward;
	[JsonUnique] public int[] requiredQuests;
}
```

## Without attributes

- Every field that `JsonUtility` reads is required and can't be `null`. Other keys are allowed.
- A number has the limits of its type. Unity's `[Range]` and `[Min]` count too, unless there is a `[JsonRange]`. They store floats, so use
  `[JsonRange]` for whole limits above 16,777,216.
- A string can be empty.
- An enum is a number of its underlying type. Values that it doesn't declare are accepted.

## Errors

These keep a type from having a schema. They show up in the window, in the menu command, and as an error in a build:

- a field that `JsonUtility` ignores, such as a `Dictionary`, `DateTime` or `int?`. Mark it `[NonSerialized]` to leave it out.
- limits that the type of the field can't have, such as `[JsonRange(0, 300)]` on a `byte`.
- an attribute on a field that it makes no sense for.
