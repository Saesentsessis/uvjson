# Validation Rules

Checks a document with a list of rules that you pick in the Inspector or make in code, and says which one failed and why.

- `Utf8RuleList` is for bytes, such as a download. `Utf16RuleList` is for a `string`.
- A list only takes rules that can check its encoding: classes that implement `IUtf8Rule` or `IUtf16Rule`. The built-in ones implement both.
- The files are yours after the import. Change them, and delete what you don't need.

| Rule | Checks that the document |
|---|---|
| `MaxLength` | isn't longer than a limit, in bytes or chars. It costs nothing, so put it first. |
| `IsNotEmpty` | has something other than whitespace |
| `IsValidJson` | is valid JSON |
| `MatchesSchema` | is valid JSON and matches a schema |
| `HasNoByteOrderMark` | doesn't start with a UTF-8 byte-order mark, which `JsonUtility` can't read. An example of a rule for UTF-8 only. |

`Example/DocumentCheck` is a component that you can try right away.

## Using a list

```csharp
using Saesentsessis.Json.Schema.Rules;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using UnityEngine;

public class SaveFileLoader : MonoBehaviour
{
	[SerializeField] private Utf16RuleList rules;

	private JsonValidationContext _context;

	private void OnEnable() => _context = rules.CreateContext(Allocator.Persistent);

	private void OnDisable() => _context.Dispose();

	public bool TryLoad(string json, object target)
	{
		if (rules.Validate(json, ref _context, out var failure) == false)
		{
			Debug.LogError(failure.ToString(json));
			return false;
		}

		JsonUtility.FromJsonOverwrite(json, target);
		return true;
	}
}
```

The rules are checked from top to bottom, up to the first one that fails; `failure.RuleIndex` says which. A document that passes costs no managed
allocation. A list without rules accepts everything, and an element that no rule is picked for accepts nothing.

`CreateContext` gives a context that is large enough for all schemas in the list. Make a new one after changing the rules.

## A rule of your own

A `[Serializable]` class with a constructor without parameters shows up in the Inspector's menu:

```csharp
using System;
using System.Text;
using Saesentsessis.Json.Schema.Rules;
using Saesentsessis.Json.Schema.Validation;
using UnityEngine;

[Serializable]
public class Mentions : IUtf8Rule, IUtf16Rule
{
	[SerializeField] private string text = "version";

	public bool Validate(ReadOnlySpan<byte> utf8, ref JsonValidationContext context, out RuleFailure failure) =>
		Result(utf8.IndexOf(Encoding.UTF8.GetBytes(text)) >= 0, out failure);

	public bool Validate(ReadOnlySpan<char> utf16, ref JsonValidationContext context, out RuleFailure failure) =>
		Result(utf16.IndexOf(text) >= 0, out failure);

	private bool Result(bool isFound, out RuleFailure failure)
	{
		failure = isFound ? default : new RuleFailure($"The document doesn't mention \"{text}\".");
		return isFound;
	}
}
```

Implement only one of the interfaces if the rule makes no sense for the other encoding. A rule that calls `JsonValidator` passes on its result with
`new RuleFailure(result)`, or `new RuleFailure(result, schema)`. If it has a schema of its own, it also implements `IScratchUser`, as `MatchesSchema` does.

A rule about a single value, such as a number in a range, is usually easier to write as a schema: `#number(min: 1, max: 100)`.
