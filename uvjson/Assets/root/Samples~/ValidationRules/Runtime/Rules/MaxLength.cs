using System;
using Saesentsessis.Json.Schema.Validation;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Rules
{
	/// <summary>
	/// The document isn't longer than a limit, in bytes for UTF-8 and in chars for UTF-16. It costs nothing, so put it before the others.
	/// </summary>
	[Serializable]
	public sealed class MaxLength : IUtf8Rule, IUtf16Rule
	{
		[Tooltip("In bytes for UTF-8, in chars for strings.")]
		[SerializeField, Min(0)] private int limit = 1024 * 1024;

		public MaxLength()
		{
		}

		public MaxLength(int limit) => this.limit = limit;

		public bool Validate(ReadOnlySpan<byte> utf8, ref JsonValidationContext context, out RuleFailure failure) =>
			Validate(utf8.Length, "bytes", out failure);

		public bool Validate(ReadOnlySpan<char> utf16, ref JsonValidationContext context, out RuleFailure failure) =>
			Validate(utf16.Length, "chars", out failure);

		private bool Validate(int length, string units, out RuleFailure failure)
		{
			if (length <= limit)
			{
				failure = default;
				return true;
			}

			failure = new RuleFailure($"The document has {length} {units}, and {limit} are allowed.");
			return false;
		}
	}
}
