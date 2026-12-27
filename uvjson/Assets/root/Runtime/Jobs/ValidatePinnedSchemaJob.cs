using Saesentsessis.Json.Schema.Validation;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Saesentsessis.Json.Schema.Jobs
{
	/// <summary>For <see cref="JsonValidator"/>: a pinned array or string with a schema.</summary>
	[BurstCompile(DisableSafetyChecks = true)]
	internal unsafe struct ValidatePinnedSchemaJob : IJob
	{
		/// <summary>The first unit of text that a <see cref="ReleasePinJob"/> releases, or null.</summary>
		[NativeDisableUnsafePtrRestriction] public void* Data;

		/// <summary>In code units.</summary>
		public int Length;
		public bool IsUtf16;
		public JsonSchemaView Schema;
		public ScheduledValidation Validation;

		public void Execute()
		{
			Validation.Run(IsUtf16 ? new JsonPayload((ushort*)Data, Length, Schema) : new JsonPayload((byte*)Data, Length, Schema));
		}
	}
}
