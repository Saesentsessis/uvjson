using System;
using Unity.Collections;

namespace Saesentsessis.Json.Schema.Validation
{
	public interface IJsonValidationRule
	{
		bool Process(ReadOnlySpan<char> data, out JsonOperationResult result);
	}
}