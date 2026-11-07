using System;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Jobs;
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
				
				var job = new ValidateJsonSchemaJob
				{
					DataPtr = dataPtr,
					Length = data.Length,
					Result = resultReference,
					Nodes = runtimeSchema.Nodes,
					Properties = runtimeSchema.Properties,
					CanBeEmpty = allowEmpty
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