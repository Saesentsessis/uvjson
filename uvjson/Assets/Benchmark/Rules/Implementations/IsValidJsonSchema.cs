using System;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Jobs;
using Saesentsessis.Json.Schema.Results;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Validation.Implementations
{
	/// <summary>
	/// Zero managed allocation JSON Schema Validator.
	/// </summary>
	[Serializable]
	public sealed class IsValidJsonSchema : IJsonValidationRule
	{
		[SerializeField] private JsonSchemaDescriptor schema;
		[SerializeField] private bool allowEmpty = true;

		public unsafe bool Process(ReadOnlySpan<char> data, out JsonOperationResult result)
		{
			using var resultReference = new NativeReference<JsonOperationResult>(Allocator.TempJob);

			fixed (char* dataPtr = data)
			{
				ref readonly var runtimeSchema = ref schema.RuntimeSchema;
				using var context = JsonValidationContext.ForSchema(runtimeSchema.AsView(),
					JsonValidationContext.DefaultMaxDepth, Allocator.TempJob);
				
				var job = new ValidateJsonSchemaUtf16Job
				{
					DataPtr = dataPtr,
					Length = data.Length,
					Result = resultReference,
					Schema = runtimeSchema.AsView(),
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
			return "[BurstJsonSchemaValidator]";
		}
	}
}