using System;
using Saesentsessis.Json.Schema.Results;

namespace Saesentsessis.Json.Schema.Validation
{
	public interface IJsonValidationRule
	{
		bool Process(ReadOnlySpan<char> data, out JsonOperationResult result);
	}

	public interface IJsonUtf8ValidationRule
	{
		bool Process(ReadOnlySpan<byte> data, out JsonOperationResult result);
	}
}