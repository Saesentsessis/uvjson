using System;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Rules
{
	/// <summary>The document is valid JSON. <see cref="MatchesSchema"/> checks that too, so a list doesn't need both.</summary>
	[Serializable]
	public sealed class IsValidJson : IUtf8Rule, IUtf16Rule
	{
		[Tooltip("The JSON standard allows an object to have a key twice. Finding out takes longer.")]
		[SerializeField] private bool rejectDuplicateKeys;

		public IsValidJson()
		{
		}

		public IsValidJson(bool rejectDuplicateKeys) => this.rejectDuplicateKeys = rejectDuplicateKeys;

		private JsonValidationOptions Options => rejectDuplicateKeys ? JsonValidationOptions.RejectDuplicateKeys : JsonValidationOptions.None;

		public bool Validate(ReadOnlySpan<byte> utf8, ref JsonValidationContext context, out RuleFailure failure)
		{
			JsonValidator.ValidateUtf8(utf8, Options, ref context, out var result);
			failure = new RuleFailure(result);

			return result.ErrorCode == JsonOperationError.None;
		}

		public bool Validate(ReadOnlySpan<char> utf16, ref JsonValidationContext context, out RuleFailure failure)
		{
			JsonValidator.ValidateUtf16(utf16, Options, ref context, out var result);
			failure = new RuleFailure(result);

			return result.ErrorCode == JsonOperationError.None;
		}
	}
}
