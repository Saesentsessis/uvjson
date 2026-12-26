using System;
using Saesentsessis.Json.Schema.Results;

namespace Saesentsessis.Json.Schema.Rules
{
	/// <summary>Why a document didn't pass a rule: the result of <see cref="JsonValidator"/>, or a message of the rule's own.</summary>
	/// <remarks>The text is only made when you ask for it. Ask while the schema of the rule is still loaded.</remarks>
	public readonly struct RuleFailure
	{
		private readonly string _message;
		private readonly JsonSchemaView _schema;

		/// <summary>For a rule that says itself what is wrong.</summary>
		public RuleFailure(string message)
		{
			this = default;
			_message = message;
		}

		/// <summary>For a rule that calls <see cref="JsonValidator"/>.</summary>
		/// <param name="result">Its result.</param>
		/// <param name="schema">The schema, if there was one: the names of missing keys come from it.</param>
		public RuleFailure(in JsonOperationResult result, in JsonSchemaView schema = default)
		{
			this = default;
			Result = result;
			_schema = schema;
		}

		private RuleFailure(in RuleFailure failure, int ruleIndex)
		{
			this = failure;
			RuleIndex = ruleIndex;
		}

		/// <summary>The result of <see cref="JsonValidator"/>. Without an error if the rule has a message of its own.</summary>
		public JsonOperationResult Result { get; }

		/// <summary>Which rule of the list it is.</summary>
		public int RuleIndex { get; }

		/// <summary>What is wrong, and where.</summary>
		/// <param name="utf8">The document that was checked.</param>
		/// <param name="showToken">False leaves out the piece of the document that is wrong. It could be private.</param>
		public string ToString(ReadOnlySpan<byte> utf8, bool showToken = true) => _message ?? Result.ToString(utf8, _schema, showToken);

		/// <inheritdoc cref="ToString(ReadOnlySpan{byte}, bool)"/>
		public string ToString(ReadOnlySpan<char> utf16, bool showToken = true) => _message ?? Result.ToString(utf16, _schema, showToken);

		internal RuleFailure At(int ruleIndex) => new(this, ruleIndex);

		/// <summary>What is wrong, without line and column.</summary>
		public override string ToString() => _message ?? Result.ToString();
	}
}
