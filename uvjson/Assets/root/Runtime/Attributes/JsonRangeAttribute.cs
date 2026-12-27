using System;

namespace Saesentsessis.Json.Schema.Attributes
{
	/// <summary>Limits of a number, or of every number in a list. Both are included.</summary>
	/// <remarks>
	/// It is used instead of <see cref="UnityEngine.RangeAttribute"/> and <see cref="UnityEngine.MinAttribute"/>, which count too but store
	/// their limits as floats. Limits that the type of the field can't have are an error.
	/// </remarks>
	[AttributeUsage(AttributeTargets.Field)]
	public sealed class JsonRangeAttribute : Attribute
	{
		public JsonRangeAttribute(long min, long max)
		{
			IsWhole = true;
			WholeMin = min;
			WholeMax = max;
			Min = min;
			Max = max;
		}

		public JsonRangeAttribute(ulong min, ulong max)
		{
			IsWhole = true;
			WholeMin = min;
			WholeMax = max;
			Min = min;
			Max = max;
		}

		public JsonRangeAttribute(double min, double max)
		{
			Min = min;
			Max = max;
		}

		public double Min { get; }
		public double Max { get; }

		/// <summary>Whether the limits were given as whole numbers, which a double can't always hold.</summary>
		internal bool IsWhole { get; }

		// They hold every long and every ulong
		internal decimal WholeMin { get; }
		internal decimal WholeMax { get; }
	}
}
