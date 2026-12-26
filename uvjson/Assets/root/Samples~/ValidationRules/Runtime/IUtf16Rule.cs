using System;
using Saesentsessis.Json.Schema.Validation;

namespace Saesentsessis.Json.Schema.Rules
{
	/// <summary>A check of a <c>string</c> or of chars, for a <see cref="Utf16RuleList"/>.</summary>
	/// <inheritdoc cref="IUtf8Rule"/>
	public interface IUtf16Rule
	{
		/// <param name="utf16">The document. A <c>string</c> converts to it.</param>
		/// <param name="context">Memory for <see cref="JsonValidator"/>, shared by all rules of the list.</param>
		/// <param name="failure">What is wrong, if the result is false.</param>
		/// <returns>Whether the document passes.</returns>
		bool Validate(ReadOnlySpan<char> utf16, ref JsonValidationContext context, out RuleFailure failure);
	}
}
