using Saesentsessis.Json.Schema.Rules;
using UnityEngine;

namespace Saesentsessis.Tests.Json.Schema.Rules
{
	/// <summary>Both kinds of list as serialized fields.</summary>
	internal sealed class RulesAsset : ScriptableObject
	{
		[SerializeField] private Utf8RuleList utf8 = new();
		[SerializeField] private Utf16RuleList utf16 = new();

		public Utf8RuleList Utf8 => utf8;
		public Utf16RuleList Utf16 => utf16;
	}
}
