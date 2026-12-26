using System;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Rules
{
	/// <summary>The document is valid JSON and matches a schema. Without a schema, no document passes.</summary>
	[Serializable]
	public sealed class MatchesSchema : IUtf8Rule, IUtf16Rule, IScratchUser
	{
		[SerializeField] private JsonSchemaDescriptor schema;
		[SerializeField] private JsonValidationOptions options;

		public MatchesSchema()
		{
		}

		public MatchesSchema(JsonSchemaDescriptor schema, JsonValidationOptions options = JsonValidationOptions.None)
		{
			this.schema = schema;
			this.options = options;
		}

		// Of a missing asset: a view that isn't created, which JsonValidator reports
		private JsonSchemaView View => schema == null ? default : schema.RuntimeSchema.AsView();

		public bool Validate(ReadOnlySpan<byte> utf8, ref JsonValidationContext context, out RuleFailure failure)
		{
			var view = View;
			JsonValidator.ValidateSchemaUtf8(utf8, view, options, ref context, out var result);
			failure = new RuleFailure(result, view);

			return result.ErrorCode == JsonOperationError.None;
		}

		public bool Validate(ReadOnlySpan<char> utf16, ref JsonValidationContext context, out RuleFailure failure)
		{
			var view = View;
			JsonValidator.ValidateSchemaUtf16(utf16, view, options, ref context, out var result);
			failure = new RuleFailure(result, view);

			return result.ErrorCode == JsonOperationError.None;
		}

		public int ScratchWordsFor(int maxDepth) => JsonValidationContext.ScratchWordsFor(View, maxDepth);
	}
}
