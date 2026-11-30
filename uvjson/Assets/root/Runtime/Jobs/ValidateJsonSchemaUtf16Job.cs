using Saesentsessis.Json.Schema.Runtime;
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
		[NativeDisableUnsafePtrRestriction]
		[ReadOnly] public char* DataPtr;
		[WriteOnly] public NativeReference<JsonOperationResult> Result;
		[ReadOnly] public int Length;

		[ReadOnly] public NativeArray<RuntimeJsonSchemaNode>.ReadOnly Nodes;
		[ReadOnly] public NativeArray<RuntimeJsonSchemaProperty>.ReadOnly Properties;
		[ReadOnly] public bool CanBeEmpty;

		public JsonValidationContext Context;

		public void Execute()
		{
			var options = CanBeEmpty ? JsonValidationOptions.AllowEmpty : JsonValidationOptions.None;
			var schema = new JsonSchemaView((RuntimeJsonSchemaNode*)Nodes.GetUnsafeReadOnlyPtr(), Nodes.Length,
				(RuntimeJsonSchemaProperty*)Properties.GetUnsafeReadOnlyPtr(), Properties.Length);

			JsonValidator.ValidateSchemaUtf16((ushort*)DataPtr, Length, schema, options, ref Context,
				out *Result.GetUnsafePtrWithoutChecks());
		}
	}
}
