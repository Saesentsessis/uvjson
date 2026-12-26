using System;
using Saesentsessis.Json.Schema.Validation;

namespace Saesentsessis.Json.Schema.Rules
{
	/// <summary>Rules for strings or chars. For the other encoding there is <see cref="Utf8RuleList"/>.</summary>
	/// <inheritdoc/>
	[Serializable]
	public sealed class Utf16RuleList : RuleList<IUtf16Rule>
	{
		public Utf16RuleList()
		{
		}

		/// <param name="rules">In the order in which they are checked.</param>
		/// <param name="maxDepth">See <see cref="JsonValidationContext.MaxDepth"/>.</param>
		public Utf16RuleList(IUtf16Rule[] rules, int maxDepth = JsonValidationContext.DefaultMaxDepth) : base(rules, maxDepth)
		{
		}

		/// <summary>Whether the document passes every rule. Call it on the main thread, because rules can use assets.</summary>
		/// <param name="utf16">The document.</param>
		/// <param name="context">From <see cref="RuleList{TRule}.CreateContext"/>.</param>
		/// <param name="failure">What is wrong, if the result is false: the first rule that failed, and why.</param>
		public bool Validate(ReadOnlySpan<char> utf16, ref JsonValidationContext context, out RuleFailure failure)
		{
			var rules = Rules;

			for (var i = 0; i < rules.Length; i++)
			{
				if (rules[i] == null)
				{
					failure = NothingPicked(i);
					return false;
				}

				if (rules[i].Validate(utf16, ref context, out failure))
					continue;

				failure = failure.At(i);
				return false;
			}

			failure = default;
			return true;
		}
	}
}
