using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Saesentsessis.Json.Schema.Jobs
{
	/// <summary>Lets the garbage collector move or collect a text again that an earlier job has read.</summary>
	/// <remarks>Without Burst, which can't free the handle.</remarks>
	internal struct ReleasePinJob : IJob
	{
		[NativeDisableUnsafePtrRestriction] public PinnedText Text;

		public void Execute() => Text.Release();
	}
}
