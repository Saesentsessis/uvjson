using System;
using Saesentsessis.Json.Schema.Results;

namespace Saesentsessis.Json.Schema.Validation.Implementations
{
	[Serializable]
	public sealed class IsBoolean : IJsonValidationRule
	{
		public bool Process(ReadOnlySpan<char> data, out JsonOperationResult result)
		{
			if (bool.TryParse(data, out _))
			{
				result = JsonOperationResult.Succeeded;
				return true;
			}

			JsonOperationResult.UnsupportedOperation(0, out result);
			return false;
		}

		public override string ToString()
		{
			return "[BooleanValidator]";
		}
	}
}