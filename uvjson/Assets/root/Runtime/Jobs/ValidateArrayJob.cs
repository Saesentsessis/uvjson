using Saesentsessis.Json.Schema.Validation;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Saesentsessis.Json.Schema.Jobs
{
	/// <summary>For <see cref="JsonValidator"/>: a native array without a schema.</summary>
	[BurstCompile(DisableSafetyChecks = true)]
	internal unsafe struct ValidateArrayJob : IJob
	{
		// Not a pointer, so that Unity notices an array that is disposed or changed too early
		[ReadOnly] public NativeArray<byte> Utf8;
		public ScheduledValidation Validation;

		public void Execute() => Validation.Run(new JsonPayload((byte*)Utf8.GetUnsafeReadOnlyPtr(), Utf8.Length));
	}
}
