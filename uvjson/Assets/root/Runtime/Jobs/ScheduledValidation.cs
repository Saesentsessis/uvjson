using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Json.Schema.Jobs
{
	/// <summary>What the jobs behind <c>JsonValidator.Schedule...</c> have in common: everything but the document and its schema.</summary>
	internal unsafe struct ScheduledValidation
	{
		[WriteOnly] private NativeReference<JsonOperationResult> _result;
		private readonly JsonValidationOptions _options;
		private readonly int _maxDepth;
		private readonly int _seenCapacity;

		public ScheduledValidation(NativeReference<JsonOperationResult> result, JsonValidationOptions options, int maxDepth, int seenCapacity)
		{
			_result = result;
			_options = options;
			_maxDepth = maxDepth > 0 ? maxDepth : JsonValidationContext.DefaultMaxDepth;
			_seenCapacity = seenCapacity > 0 ? seenCapacity : JsonValidationContext.DefaultSeenCapacity;
		}

		/// <summary>From inside a job, where <see cref="Allocator.Temp"/> is given back when the job ends.</summary>
		public void Run(in JsonPayload payload)
		{
			payload.GetNeeds(_options, _maxDepth, _seenCapacity, out var scratchWords, out var seenCapacity);

			var context = new JsonValidationContext(_maxDepth, scratchWords, seenCapacity, Allocator.Temp);
			payload.Validate(_options, ref context, out *_result.GetUnsafePtrWithoutChecks());
			context.Dispose();
		}
	}
}
