using System;
using Saesentsessis.Json.Schema.Jobs;
using Saesentsessis.Json.Schema.Results;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Validation.Implementations
{
	// ToDO: refactor this class to use function pointers, nullifying
	// ToDo: the overhead of managed to unmanaged code transition
	
	/// <summary>
	/// Zero allocation JSON Validator.
	/// </summary>
	/// <remarks>
	/// Has insignificant overhead compared to legacy validator
	/// for small (less than ~100 characters) JSON payloads.
	/// </remarks>
	[Serializable]
	public sealed class IsValidJson : IJsonValidationRule
	{
		[SerializeField] private bool allowEmpty = true;
		
		public unsafe bool Process(ReadOnlySpan<char> data, out JsonOperationResult result)
		{
			using var resultReference = new NativeReference<JsonOperationResult>(Allocator.TempJob);
			using var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, 0, 0, Allocator.TempJob);

			fixed (char* dataPtr = data)
			{
				var job = new ValidateJsonUtf16Job
				{
					DataPtr = dataPtr,
					Length = data.Length,
					Result = resultReference,
					Options = allowEmpty ? JsonValidationOptions.AllowEmpty : JsonValidationOptions.None,
					Context = context
				};
				
				job.RunByRef();
				
				result = resultReference.Value;

				return result.ErrorCode == JsonOperationError.None;
			}
		}

		public override string ToString()
		{
			return "[BurstJsonValidator]";
		}
	}
}