using System;

namespace Saesentsessis.Json.Schema.Validation
{
	/// <summary>
	/// Per-call switches for <see cref="JsonValidator"/>. Zero (<see cref="None"/>) is the default behaviour.
	/// </summary>
	/// <remarks>
	/// A flags enum rather than a struct so it can cross the managed-to-Burst boundary by value.
	/// </remarks>
	[Flags]
	public enum JsonValidationOptions : uint
	{
		None = 0,

		/// <summary>An input that is empty or only whitespace is valid.</summary>
		AllowEmpty = 1u << 0,

		/// <summary>
		/// A schema's string length limits count Unicode code points: an emoji is 1, not the 2 of
		/// <c>string.Length</c>.
		/// </summary>
		/// <remarks>
		/// By default they count what C#'s <c>string.Length</c> is after deserialization: UTF-16 units, with every
		/// escape decoded, whatever the encoding of the input.
		/// </remarks>
		StringLengthInCodePoints = 1u << 1,

		/// <summary>
		/// A schema's string length limits count the raw units between the quotes, as written: bytes for UTF-8 input,
		/// chars for UTF-16 input, escapes not decoded. The cheapest to check, but the same document can pass in one
		/// encoding and fail in the other. Excludes <see cref="StringLengthInCodePoints"/>.
		/// </summary>
		StringLengthInInputUnits = 1u << 2,

		/// <summary>
		/// Structural validation fails on an object with the same key twice. The JSON standard allows it, so by default it is
		/// valid. Slower, because every key is read. Schema validation always fails on it, with or without this option.
		/// </summary>
		RejectDuplicateKeys = 1u << 3,
	}
}
