# JsonSchemas

`Saesentsessis.Json.Schema.Authoring.JsonSchemas`, a static class: the schemas of the C# types that you mark with
[`[JsonSchema]`](SchemaAttributes.md). They accept what `UnityEngine.JsonUtility` can read into the type without losing or changing a value.

| | |
|---|---|
| `For<T>()`, `For(type)` | The [view](NativeJsonSchema.md#jsonschemaview) of the type's schema. Throws `InvalidOperationException` if there is none, and says why. |
| `TryGet(type, out schema)` | The same, but returns false |

```csharp
using System;
using Saesentsessis.Json.Schema.Attributes;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using UnityEngine;

[Serializable, JsonSchema]
public class PlayerProfile
{
	public string name;
	[JsonRange(1, 100)] public int level;
}

public static class ProfileReader
{
	public static PlayerProfile Read(string json)
	{
		var schema = JsonSchemas.For<PlayerProfile>();
		var context = JsonValidationContext.ForSchema(schema, JsonValidationContext.DefaultMaxDepth, Allocator.Temp);

		JsonValidator.ValidateSchemaUtf16(json, schema, JsonValidationOptions.None, ref context, out var result);
		context.Dispose();

		if (result.ErrorCode == JsonOperationError.None)
			return JsonUtility.FromJson<PlayerProfile>(json);

		Debug.LogError(result.ToString(json, schema));
		return null;
	}
}
```

For many documents, create the context once and keep it: see [its notes](JsonValidationContext.md#notes).

- Call these methods on the main thread. The view can go to any job.
- The schemas live until scripts reload or the application quits. There is nothing to dispose.
- In the Editor, a schema is made from the type when you first ask for it.
- A player has the schemas that the build made, and can't make others.

## Builds

Every build makes the schemas of all marked types and puts them into the player. An error in one of them stops the build. During the build there
is a folder `Assets/uvjson.Generated`, which is deleted afterwards. After a failed build in batch mode it stays until the next one, so leave it
out of version control.

## In the Editor

- `Window > Saesentsessis > uvjson > Schemas from C#` lists the marked types with their schemas or errors.
- `Tools > Saesentsessis > uvjson > Rebuild Schemas` makes all of them again and logs the errors. It writes no files.

### JsonSchemasMenu

`Saesentsessis.Editor.Json.Schema.Windows.JsonSchemasMenu.Rebuild()` is the same command for scripts, for example to check the types in CI. It
returns false if a type has an error.
