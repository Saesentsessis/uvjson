using System;
using Saesentsessis.Json.Schema.Validation;

namespace Saesentsessis.Json.Schema.Rules
{
	/// <summary>A check of a UTF-8 document, for a <see cref="Utf8RuleList"/>.</summary>
	/// <remarks>
	/// A rule that can also check a <c>string</c> implements <see cref="IUtf16Rule"/> too. To be offered in the Inspector it has to be a
	/// <c>[Serializable]</c> class with a constructor without parameters.
	/// </remarks>
	public interface IUtf8Rule
	{
		/// <param name="utf8">The document.</param>
		/// <param name="context">Memory for <see cref="JsonValidator"/>, shared by all rules of the list.</param>
		/// <param name="failure">What is wrong, if the result is false.</param>
		/// <returns>Whether the document passes.</returns>
		bool Validate(ReadOnlySpan<byte> utf8, ref JsonValidationContext context, out RuleFailure failure);
	}
}
