using System;

namespace Saesentsessis.Json.Schema.Attributes
{
	/// <summary>Limits of the length of a string, or of every string in a list. Both are included.</summary>
	/// <remarks>
	/// The length is that of <see cref="string.Length"/>, unless <see cref="JsonValidationOptions"/> say otherwise. Without this attribute any
	/// string is accepted, an empty one too.
	/// </remarks>
	[AttributeUsage(AttributeTargets.Field)]
	public sealed class JsonLengthAttribute : Attribute
	{
		public JsonLengthAttribute(int min = 0, int max = int.MaxValue)
		{
			Min = min;
			Max = max;
		}

		public int Min { get; }
		public int Max { get; }
	}
}
