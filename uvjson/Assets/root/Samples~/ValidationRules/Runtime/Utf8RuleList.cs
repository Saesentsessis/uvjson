using System;
using Saesentsessis.Json.Schema.Validation;

namespace Saesentsessis.Json.Schema.Rules
{
	/// <summary>Rules for UTF-8 documents, such as the bytes of a download. For the other encoding there is <see cref="Utf16RuleList"/>.</summary>
	/// <inheritdoc/>
	[Serializable]
	public sealed class Utf8RuleList : RuleList<IUtf8Rule>
	{
		public Utf8RuleList()
		{
		}

		/// <param name="rules">In the order in which they are checked.</param>
		/// <param name="maxDepth">See <see cref="JsonValidationContext.MaxDepth"/>.</param>
		public Utf8RuleList(IUtf8Rule[] rules, int maxDepth = JsonValidationContext.DefaultMaxDepth) : base(rules, maxDepth)
		{
		}

		/// <summary>Whether the document passes every rule. Call it on the main thread, because rules can use assets.</summary>
		/// <param name="utf8">The document.</param>
		/// <param name="context">From <see cref="RuleList{TRule}.CreateContext"/>.</param>
		/// <param name="failure">What is wrong, if the result is false: the first rule that failed, and why.</param>
		public bool Validate(ReadOnlySpan<byte> utf8, ref JsonValidationContext context, out RuleFailure failure)
		{
			var rules = Rules;

			for (var i = 0; i < rules.Length; i++)
			{
				if (rules[i] == null)
				{
					failure = NothingPicked(i);
					return false;
				}

				if (rules[i].Validate(utf8, ref context, out failure))
					continue;

				failure = failure.At(i);
				return false;
			}

			failure = default;
			return true;
		}
	}
}
