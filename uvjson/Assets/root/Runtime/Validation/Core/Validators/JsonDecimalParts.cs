using UnityEngine;

namespace Saesentsessis.Json.Schema.Validation.Core.Validators
{
	/// <summary>Where the digits of a decimal number are, in code units from the start of the input.</summary>
	internal struct JsonDecimalParts
	{
		public RangeInt Whole;

		/// <summary>Empty without a fraction.</summary>
		public RangeInt Fraction;

		/// <summary>Empty without an exponent; a '-' may stand before it.</summary>
		public RangeInt Exponent;
	}
}
