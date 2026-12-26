# Schemas from C# types: design

Status, 2026-12-26: built up to the window (steps 1 to 4 of the [order of work](#order-of-work)). The analyzer isn't. Points marked **Proposed** are not confirmed yet. The rest was decided or measured;
see [Decisions](#decisions).

## Goal

Mark a class, and its JSON can be checked before `JsonUtility` reads it, without writing a schema by hand:

```csharp
[Serializable, JsonSchema]
public class ShopConfig
{
	public int version;
	[JsonRange(0, 100)] public int discountPercent;
	[JsonLength(min: 1)] public string currency;
	[JsonOptional, JsonNullable] public string banner;
	public List<ShopItem> items;
}

[Serializable]
public class ShopItem
{
	public string id;
	public float price;
}
```

```csharp
var schema = JsonSchemas.For<ShopConfig>(); // a JsonSchemaView, as for any other schema
```

`JsonUtility` needs this more than most: it never reports a wrong value. `2147483648` becomes `-2147483648` in an `int`, `"x"` and
`true` become `0`, and a missing or misspelled field keeps its default.

**The rule for everything below: a document that the schema accepts is read by `JsonUtility` without losing or changing a value that
the class has a field for.** Rounding to `float` or `double` is the exception.

First serializer: `JsonUtility`. Next: Newtonsoft and System.Text.Json.

## How it works

One reader goes through the type with reflection and writes `.uvjsonschema` text. The existing compiler does the rest.

| Where | What happens |
|---|---|
| Editor, edit and play mode | `For<T>()` generates and compiles the schema on first use and keeps it until scripts reload |
| Build | every marked type is compiled into one asset, which goes into the player |
| Player | `For<T>()` takes the schema from that asset. No reflection |

Text in between, instead of nodes, because:

- the format's rules stay in one compiler. The Inspector sample already has a second one that must be kept in step;
- the result can be read, compared in tests and exported to a file.

`ShopConfig` becomes:

```
#flexible {
	"version": #number(min: -2147483648, max: 2147483647),
	"discountPercent": #number(min: 0, max: 100),
	"currency": #string(min: 1),
	#optional "banner": #nullable #string(empty: true),
	"items": [ #flexible {
		"id": #string(empty: true),
		"price": #decimal(min: -3.4028235677973e38, max: 3.4028235677973e38)
	} ]
}
```

A class used more than once is written once, with `#anchor` and `#ref`, named after the class (`ShopItem`, then `ShopItem_2` for another
class of that name).

### Why the player doesn't generate schemas

Measured with test players (2022.3.62f3 with Mono at the first three levels, 6000.3.16f1 with IL2CPP at High):

| Managed Stripping Level | Fields that code never uses |
|---|---|
| Minimal, Low | kept |
| Medium, High | **removed**, also in a class whose attribute derives from `[Preserve]` |

At Medium and High, reflection in the player sees only part of the class, so a schema made there would miss required fields without any
error. The baked one is made in the Editor, where the class is whole. So there is no call that generates a schema in the player.

## Marking types

| Attribute | On | Meaning |
|---|---|---|
| `[JsonSchema]` | class, struct | make a schema for this type |
| `[assembly: JsonSchema(typeof(Document<ShopConfig>))]` | assembly | the same for a closed generic type, or a type you can't edit |
| `[JsonOptional]` | field | the key can be missing |
| `[JsonNullable]` | field | the value can be `null` |
| `[JsonRange(min, max)]` | number, or list of them | limits, both included. Has a `long` and a `double` form |
| `[JsonLength(min, max)]` | string, or list of them | limits on the string's length |
| `[JsonUnique]`, `[JsonUnique("id")]` | list, array | `#unique`, `#unique(id)` |

- Only the outermost type is marked. The types of its fields are included by themselves.
- Unity's `[Range]` and `[Min]` count as limits too. `[JsonRange]` wins if a field has both. `[Range]` stores floats, so whole limits
  above 16,777,216 can be rounded: use `[JsonRange]` there.
- Limits on a list apply to its elements, as Unity does it with `[Range]`. `[JsonNullable]` on a list is about the list.
- **Proposed:** `[JsonLength]` and `[JsonUnique]` are in the first version, because the format has both already.
- C# 9 has no generic attributes, so `[assembly: JsonSchema<Document<ShopConfig>>]` isn't possible in Unity 2022.3.

## What each field becomes

Fields are the ones `JsonUtility` reads: public or `[SerializeField]`, not `static`, `const`, `readonly` or `[NonSerialized]`, those of
base classes included. Every object is `#flexible`: unknown keys are allowed. Every field is required unless it's `[JsonOptional]`.

| C# | Schema |
|---|---|
| `sbyte` … `uint`, `char` | `#number` with the limits of the type. `char` is a number in `JsonUtility` |
| `long` | `#number` |
| `ulong` | `#number(min: 0)`. Values above 9,223,372,036,854,775,807 are rejected, because `#number` is a `long` |
| `float` | `#decimal` within ±3.4028235677973e38, the largest that still rounds to a finite `float` |
| `double` | `#decimal` |
| `bool` | `#bool` |
| `string` | `#string(empty: true)`: `JsonUtility` writes a null string as `""` |
| enum | `#number` with the limits of its underlying type (`int` unless declared otherwise), see [Enums](#enums) |
| `T[]`, `List<T>` | `[ … ]` |
| `[Serializable]` class or struct | `#flexible { … }` |
| `Vector2/3/4`, `Vector2Int/3Int`, `Quaternion`, `Color`, `Color32`, `Rect`, `RectInt`, `Bounds`, `BoundsInt`, `LayerMask` | a fixed shape, from what `JsonUtility` writes (`Bounds` has `m_Center` and `m_Extent`). `Rect` and `LayerMask` also need the key `serializedVersion`: without `"2"` there, `JsonUtility` reads a `Rect` as zeros and some masks as others |

Limits of a `float` include the float nearest to them: a field with `0.3f` is written as `0.30000001192092896`, which has to pass a limit of 0.3.

### Enums

An enum field is checked as a number of its underlying type: `enum Rarity : byte` accepts 0 to 255. It arrives as it was sent, and the game
checks what it means. Whether the enum declares the value isn't checked. Limits from the lowest to the highest declared value would only
look like a check: with 0, 1, 2 and 4 declared, a 3 passes.

A real check needs a list of allowed values in the schema format, such as `#number(values: 0, 1, 2, 4)`, with a rule for `[Flags]`. With
Newtonsoft, enums can also be names, which needs the same for strings. That is a feature of its own, for later.

### What is an error

`JsonUtility` skips these without a word, so generating the schema fails and names the field. `[NonSerialized]` leaves a field out on purpose.

- `Dictionary`, `T?`, `decimal`, `DateTime`, `Guid`, `object`, tuples, interfaces, abstract classes, lists in lists, other collections,
  64-bit enums, and classes without `[Serializable]`. Only public fields and `[SerializeField]` ones count: a private `Dictionary` is fine.
- A `readonly` field with `[SerializeField]`.
- A class field of its own type, or of a type that derives from it. A list of it works.
- `[SerializeReference]` fields and references to Unity objects. `JsonUtility` does write those, but as ids that mean nothing outside the
  running game.
- `AnimationCurve`, `Gradient`, `Hash128`, `Matrix4x4`. **Proposed:** not in the first version.
- A type with a cycle that no document can end: `A` has a field `B`, `B` has a field `A`, both required. `[JsonOptional]` or
  `[JsonNullable]` on one of them, or a list, ends it.
- Two fields with one name (a field hidden with `new`).
- A limit that is wider than the type (Unity's `[Range]` and `[Min]` may be as wide as a float can tell: `[Range(0, int.MaxValue)]` is fine), limits the wrong way round, or an attribute on a type it can't apply to.
- A root that isn't a class or struct of the project (`JsonUtility` can't read a list or a `Rect` as the root), or an open generic type.

All errors of a type are collected and shown together: `ShopConfig.items[].price: ...`.

## Using a schema

```csharp
public static class JsonSchemas
{
	public static JsonSchemaView For<T>();
	public static JsonSchemaView For(Type type);
	public static bool TryGet(Type type, out JsonSchemaView schema);
}
```

- `For` throws if there is no schema: the type isn't marked, or it has an error (the message has them all). That is a mistake in the code,
  not in the data. `TryGet` returns false.
- The schemas belong to `JsonSchemas` and live until scripts reload or the player quits. Nothing to dispose.
- The first call is for the main thread, because it loads the asset. The view can go to any job.
- **Proposed:** no `Validate<T>(json)` for now. It would have to hide a context, which takes about 121 KB for a `#flexible` schema and is
  one per thread. The README shows the three lines instead.

## Rebuilding by hand

`Tools > Saesentsessis > uvjson > Rebuild Schemas` generates and compiles every marked type again and replaces the
schemas that the Editor uses. The Console then lists the types, or each error with its type and field. It writes no files.

- It's the way to check all types at once without a build. Otherwise an error only shows when `For<T>()` first needs that type.
- Views handed out earlier stay valid, also in play mode and in running jobs: a schema that comes out the same is kept, and the memory of
  one that changed is only released when scripts reload.
- `JsonSchemasMenu.Rebuild()` does the same for build scripts and returns false after an error, so that CI can check the types without a build.

## Baking

1. At the start of a build (`IPreprocessBuildWithReport`), collect the marked types with `TypeCache`, leaving out assemblies that aren't in
   the player.
2. Generate and compile all of them. **Any error stops the build**, with all errors of all types.
3. Write one catalog asset to `Assets/uvjson.Generated/Resources/`: per type its name and a `JsonSchemaDataBlob`, the same asset that a
   `.uvjsonschema` file imports to.
4. After the build, delete the folder. Nothing stays in the project, and every build bakes again.

Measured: an asset written at step 3 is in the player, on both versions. **After a build that fails, Unity doesn't call the
clean-up**, and the folder stays. So it is also deleted when the Editor loads and once the failed build is over. In batch mode the Editor quits before
that, and the folder stays until the next build. It could only do harm in version control: the Editor never reads it, and the next build writes a new one.

Types are found by full name and assembly name, without versions, and with the names of system assemblies left out, since those differ
between runtimes. A tool that renames classes in the build breaks this, but also the field names that `JsonUtility` needs.

**A field inside `#if UNITY_EDITOR` is in the baked schema but not in the player's class**, because the Editor's version of the class is
the one being read. It would be required in every document. Mark such a field `[NonSerialized]` or `[JsonOptional]`; the analyzer warns.

## In the Editor

- `Tools > Saesentsessis > uvjson > Rebuild Schemas`, see [above](#rebuilding-by-hand).
- `Window > Saesentsessis > uvjson > Schemas from C#`: the marked types, their errors, the size and text of each schema, `Copy`, and `Save As...`
  for a `.uvjsonschema` file. The saved file is a copy and doesn't follow the class. The window makes the schemas of all types when it's first
  drawn after a script reload, and nothing while it's hidden.
- Types aren't checked after every script reload: that would make each reload slower. The analyzer covers most of it.

## Analyzer

The same rules while typing, in a DLL inside the package. The generator checks everything itself, so the analyzer is only convenience.

| Id | Severity | Finds |
|---|---|---|
| `UVJ001` | error | `[JsonRange]` wider than the field's type, or the wrong way round |
| `UVJ002` | error | a field that `JsonUtility` can't read, in a marked type or one it contains |
| `UVJ003` | error | `[JsonSchema]` on an open generic type |
| `UVJ004` | error | `JsonSchemas.For<T>()` for a type that isn't marked |
| `UVJ005` | warning | an attribute that has no effect |
| `UVJ006` | warning | a required field inside `#if UNITY_EDITOR` |

Unity runs an analyzer in the assembly it belongs to and those that reference it, so users have nothing to set up. To check when it's built:
which Roslyn version 2022.3 accepts, and types from other assemblies, whose source the analyzer doesn't see.

## Code layout

| Part | Assembly |
|---|---|
| Attributes, `JsonSchemas`, `JsonSchemaCatalog` (the asset) | `Saesentsessis.Json.Schema.Runtime` |
| `JsonUtilityTypeReader` (from a type to `JsonTypeNode`s, with the errors; one reader per serializer), `JsonSchemaTextWriter`, `GeneratedSchemas` (the Editor's schemas), `JsonSchemaBaker`, `JsonSchemasMenu` | `Saesentsessis.Json.Schema.Editor`, `Scripts/CSharp` |
| Analyzer | its own project, shipped as a DLL |

In the Editor, the Editor assembly gives `JsonSchemas` a function that makes the schema of a type, so the player has no generator code.

Newtonsoft and System.Text.Json differ in what counts as a field, its name, whether `null` and a missing key are allowed, and how enums
and dates are written. All of that is in the reader; writer, baking and window stay. `[JsonSchema]` then gets an option for the
serializer. Dictionaries, enums as names and `T?` need it; the first two also need new features in the schema format.

## Tests

- **Against `JsonUtility`, with random values:** for every test type, `ToJson` of an instance within its limits passes the schema. For
  documents with random damage: if the schema accepts one, then `FromJson` and `ToJson` give back every value that the class has.
- Every row of the tables above, with its text and its error.
- The generated text against saved copies, and all of it through the compiler.
- A build test in a scratch project: Mono and IL2CPP, High stripping, `For<T>()` in the player, a build that fails, no folder left over.
- The first real user: `LocalConfigDocument<T>` of remote-config-module.

## Order of work

1. Attributes, reader, text writer, errors, tests against `JsonUtility`.
2. `JsonSchemas` with generation in the Editor, and `Rebuild Schemas`.
3. Baking, and the build tests.
4. Window and export.
5. Analyzer.
6. README and changelog.

After step 3 it can be used in a game.

## Decisions

Answered on 2026-12-26:

- No generating in the player, only baked schemas.
- The baked asset is deleted after the build. A menu command rebuilds the schemas and reports, without writing files.
- An enum field is a number within the limits of its underlying type. Whether the value is declared isn't checked for now.
- `ulong` goes up to the `long` limit, and there is no switch that forbids unknown keys. `[JsonSchema(Strict = true)]` could come later, to
  find misspelled optional keys, which now pass without a message.

## Known limits

- An enum value that isn't declared passes.
- `JsonUtility` stops after about 12 nested objects. A document that nests a class in itself deeper than that passes, and loses the rest.
- A number too large for a double (`1e309`) under a key that the class doesn't have passes, and then makes `FromJson` throw.
- Types that you can't edit can be marked through the assembly, but their fields can't be made optional or given limits.
- Elements of a list can't be nullable, and a list's length can't be limited: the format has no array length.
