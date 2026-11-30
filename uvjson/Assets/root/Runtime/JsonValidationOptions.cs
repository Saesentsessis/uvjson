using System;

namespace Saesentsessis.Json.Schema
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
	}
}
