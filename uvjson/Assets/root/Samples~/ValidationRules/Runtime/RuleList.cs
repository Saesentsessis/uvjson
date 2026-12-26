using System;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Rules
{
	/// <summary>Rules that a document has to pass, in this order. Use <see cref="Utf8RuleList"/> or <see cref="Utf16RuleList"/>.</summary>
	/// <remarks>
	/// It can be a field of a component or an asset, with the rules picked in the Inspector, or be made in code. It holds no native memory:
	/// keep the context from <see cref="CreateContext"/> next to it, and dispose that.
	/// </remarks>
	[Serializable]
	public abstract class RuleList<TRule> where TRule : class
	{
		[Tooltip("Checked from top to bottom, up to the first one that fails. Put the cheap ones first.")]
		[SerializeReference, SubclassPicker] private TRule[] rules;

		[Tooltip("How deep values can be nested. The root is 1.")]
		[SerializeField, Min(1)] private int maxDepth = JsonValidationContext.DefaultMaxDepth;

		protected RuleList() => rules = Array.Empty<TRule>();

		protected RuleList(TRule[] rules, int maxDepth)
		{
			this.rules = rules ?? throw new ArgumentNullException(nameof(rules));
			this.maxDepth = maxDepth;
		}

		/// <summary>The rules. One that nothing was picked for is null, and no document passes it.</summary>
		public ReadOnlySpan<TRule> Rules => rules;

		public int MaxDepth => maxDepth;

		/// <summary>
		/// A context that is large enough for all rules. Keep it for as many documents as you like, use it on one thread at a time, and
		/// dispose it. Make another one after changing the rules.
		/// </summary>
		public JsonValidationContext CreateContext(Allocator allocator)
		{
			var scratchWords = 0;

			foreach (var rule in rules)
			{
				if (rule is IScratchUser user)
					scratchWords = Math.Max(scratchWords, user.ScratchWordsFor(maxDepth));
			}

			return new JsonValidationContext(maxDepth, scratchWords, allocator);
		}

		// An unfinished list must not let everything through
		private protected static RuleFailure NothingPicked(int ruleIndex) => new RuleFailure("No rule is picked here.").At(ruleIndex);
	}
}
