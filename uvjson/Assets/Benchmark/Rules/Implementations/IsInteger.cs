using System;
using System.Globalization;
using Saesentsessis.Json.Schema.Results;

namespace Saesentsessis.Json.Schema.Validation.Implementations
{
	[Serializable]
	public sealed class IsInteger : IJsonValidationRule
	{
		public bool Process(ReadOnlySpan<char> data, out JsonOperationResult result)
		{
			if (int.TryParse(data, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
			{
				result = JsonOperationResult.Succeeded;
				return true;
			}

			JsonOperationResult.UnsupportedOperation(0, out result);
			return false;
		}

		public override string ToString()
		{
			return "[IntegerValidator]";
		}
	}
}