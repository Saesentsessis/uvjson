using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Saesentsessis.Json.Schema.Jobs
{
	/// <summary>
	/// Runs <see cref="JsonValidator.ValidateUtf16"/> as a job.
	/// </summary>
	/// <remarks>
	/// <see cref="Context"/> is the caller's: create it before scheduling (an uncreated one fails with
	/// <see cref="JsonOperationError.InvalidContext"/>), use one per concurrently running job, and dispose it after
	/// the job completes.
	/// </remarks>
	[BurstCompile(DisableSafetyChecks = true)]
	public unsafe struct ValidateJsonUtf16Job : IJob
	{
		[NativeDisableUnsafePtrRestriction] public char* DataPtr;
		[WriteOnly] public NativeReference<JsonOperationResult> Result;
		public int Length;

		public JsonValidationOptions Options;

		public JsonValidationContext Context;

		public void Execute()
		{
			JsonValidator.ValidateUtf16((ushort*)DataPtr, Length, Options, ref Context, out *Result.GetUnsafePtrWithoutChecks());
		}
	}
}
