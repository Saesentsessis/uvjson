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
		[NativeDisableUnsafePtrRestriction]
		[ReadOnly] public char* DataPtr;
		[WriteOnly] public NativeReference<JsonOperationResult> Result;
		[ReadOnly] public int Length;
		[ReadOnly] public bool CanBeEmpty;

		public JsonValidationContext Context;

		public void Execute()
		{
			var options = CanBeEmpty ? JsonValidationOptions.AllowEmpty : JsonValidationOptions.None;

			JsonValidator.ValidateUtf16((ushort*)DataPtr, Length, options, ref Context, out *Result.GetUnsafePtrWithoutChecks());
		}
	}
}
