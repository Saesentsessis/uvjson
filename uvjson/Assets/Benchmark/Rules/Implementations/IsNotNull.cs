using System;
using Saesentsessis.Json.Schema.Results;

namespace Saesentsessis.Json.Schema.Validation.Implementations
{
	[Serializable]
	public sealed class IsNotEmpty : IJsonValidationRule
	{
		public bool Process(ReadOnlySpan<char> data, out JsonOperationResult result)
		{
			if (data.IsEmpty)
			{
				JsonOperationResult.EmptyStream(0, out result);
				return false;
			}

			result = JsonOperationResult.Succeeded;
			return true;
		}

		public override string ToString()
		{
			return "[EmptyStreamValidator]";
		}
	}
}