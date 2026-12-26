using System;
using Saesentsessis.Json.Schema.Validation;

namespace Saesentsessis.Json.Schema.Rules
{
	/// <summary>
	/// The document has something other than whitespace. <see cref="IsValidJson"/> and <see cref="MatchesSchema"/> check that too, unless
	/// <see cref="JsonValidationOptions.AllowEmpty"/> is set.
	/// </summary>
	[Serializable]
	public sealed class IsNotEmpty : IUtf8Rule, IUtf16Rule
	{
		private const string Message = "The document is empty.";

		private static bool IsWhitespace(int unit) => unit is ' ' or '\t' or '\n' or '\r';

		public bool Validate(ReadOnlySpan<byte> utf8, ref JsonValidationContext context, out RuleFailure failure)
		{
			foreach (var unit in utf8)
			{
				if (IsWhitespace(unit))
					continue;

				failure = default;
				return true;
			}

			failure = new RuleFailure(Message);
			return false;
		}

		public bool Validate(ReadOnlySpan<char> utf16, ref JsonValidationContext context, out RuleFailure failure)
		{
			foreach (var unit in utf16)
			{
				if (IsWhitespace(unit))
					continue;

				failure = default;
				return true;
			}

			failure = new RuleFailure(Message);
			return false;
		}
	}
}
