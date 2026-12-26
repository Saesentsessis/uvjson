using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Saesentsessis.Json.Schema.Jobs
{
	/// <summary>
	/// Runs <see cref="JsonValidator.ValidateSchemaUtf16"/> as a job.
	/// </summary>
	/// <remarks>
	/// <see cref="Context"/> is the caller's: create it before scheduling, preferably with
	/// <see cref="JsonValidationContext.ForSchema"/> (an uncreated one fails with
	/// <see cref="JsonOperationError.InvalidContext"/>), use one per concurrently running job, and dispose it after
	/// the job completes.
	/// </remarks>
	[BurstCompile(DisableSafetyChecks = true)]
	public unsafe struct ValidateJsonSchemaUtf16Job : IJob
	{
		[NativeDisableUnsafePtrRestriction] public char* DataPtr;
		[WriteOnly] public NativeReference<JsonOperationResult> Result;
		public int Length;

		/// <summary>From <see cref="NativeJsonSchema.AsView"/>. The schema has to outlive the job.</summary>
		public JsonSchemaView Schema;

		public JsonValidationOptions Options;

		public JsonValidationContext Context;

		public void Execute()
		{
			JsonValidator.ValidateSchemaUtf16((ushort*)DataPtr, Length, Schema, Options, ref Context,
				out *Result.GetUnsafePtrWithoutChecks());
		}
	}
}
