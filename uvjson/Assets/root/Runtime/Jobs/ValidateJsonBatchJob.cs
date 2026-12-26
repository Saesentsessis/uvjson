using System.Diagnostics;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Jobs
{
	/// <summary>
	/// Validates many documents, each against its own schema or none, on all worker threads. The result of
	/// <see cref="Payloads"/>[i] goes to <see cref="Results"/>[i]; a faulty document doesn't affect the others.
	/// </summary>
	/// <remarks>
	/// It needs no <see cref="JsonValidationContext"/>: each thread makes its own. A single document is never split between threads.
	/// <see cref="JsonBatch"/> does the rest of the work for strings and arrays.
	/// </remarks>
	[BurstCompile(DisableSafetyChecks = true)]
	public unsafe struct ValidateJsonBatchJob : IJobParallelForBatch
	{
		/// <summary>What <see cref="Schedule"/> gives a thread at a time, in bytes. Less isn't worth handing out.</summary>
		internal const int BatchBytes = 4096;

		[ReadOnly] public NativeArray<JsonPayload> Payloads;

		/// <summary>As long as <see cref="Payloads"/>.</summary>
		[WriteOnly] public NativeArray<JsonOperationResult> Results;

		/// <summary>For all documents.</summary>
		public JsonValidationOptions Options;

		/// <summary>See <see cref="JsonValidationContext.MaxDepth"/>. 0 is <see cref="JsonValidationContext.DefaultMaxDepth"/>.</summary>
		public int MaxDepth;

		/// <summary>
		/// See <see cref="JsonValidationContext.SeenCapacity"/>, for each document. 0 is <see cref="JsonValidationContext.DefaultSeenCapacity"/>.
		/// </summary>
		public int SeenCapacity;

		// Every thread has a copy of the job, and temporary memory lasts until it has no more batches. A context for each batch would add up
		private JsonValidationContext _context;

		/// <summary>Validates all <see cref="Payloads"/>, in batches that fit their size.</summary>
		public JobHandle Schedule(JobHandle dependsOn = default)
		{
			var count = Payloads.Length;
			CheckPayloads(Payloads);

			return count > 0 ? this.ScheduleParallel(count, BatchSizeFor(count, ByteCountOf(Payloads)), dependsOn) : dependsOn;
		}

		/// <summary>Validates all <see cref="Payloads"/> on this thread.</summary>
		public void Run()
		{
			CheckPayloads(Payloads);

			if (Payloads.Length > 0)
				this.Run(Payloads.Length, Payloads.Length);
		}

		// Not public: called on a struct that the caller keeps, it would leave a context there whose memory is gone in the next frame
		void IJobParallelForBatch.Execute(int startIndex, int count)
		{
			var payloads = (JsonPayload*)Payloads.GetUnsafeReadOnlyPtr() + startIndex;
			var results = (JsonOperationResult*)Results.GetUnsafePtr() + startIndex;
			count = math.min(count, math.min(Payloads.Length, Results.Length) - startIndex);

			ReserveContext(payloads, count);

			for (var i = 0; i < count; i++)
				payloads[i].Validate(Options, ref _context, out results[i]);
		}

		[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
		private static void CheckPayloads(NativeArray<JsonPayload> payloads)
		{
			for (var i = 0; i < payloads.Length; i++)
				payloads[i].CheckExists();
		}

		internal static long ByteCountOf(NativeArray<JsonPayload> payloads)
		{
			var bytes = 0L;

			for (var i = 0; i < payloads.Length; i++)
				bytes += payloads[i].ByteCount;

			return bytes;
		}

		internal static int BatchSizeFor(int count, long bytes)
		{
			var batches = math.clamp(bytes / BatchBytes, 1, count);

			return (int)((count + batches - 1) / batches);
		}

		private void ReserveContext(JsonPayload* payloads, int count)
		{
			var maxDepth = MaxDepth > 0 ? MaxDepth : JsonValidationContext.DefaultMaxDepth;
			var maxSeenCapacity = SeenCapacity > 0 ? SeenCapacity : JsonValidationContext.DefaultSeenCapacity;
			var scratchWords = 0;
			var seenCapacity = 0;

			for (var i = 0; i < count; i++)
			{
				var needsSeenValues = (Options & JsonValidationOptions.RejectDuplicateKeys) != 0;

				if (payloads[i].HasSchema)
				{
					var needs = payloads[i].Needs;
					needsSeenValues = needs.NeedsSeenValues;
					scratchWords = math.max(scratchWords, JsonValidationContext.ScratchWordsFor(needs, maxDepth));
				}

				// Every key, element, object and array takes at least one unit, so a short document can't need all of it
				if (needsSeenValues)
					seenCapacity = math.max(seenCapacity, math.min(payloads[i].Length, maxSeenCapacity));
			}

			if (_context.IsCreated && scratchWords <= _context.ScratchWords && seenCapacity <= _context.SeenCapacity)
				return;

			if (_context.IsCreated)
			{
				// Growing step by step would leave all the smaller ones behind
				scratchWords = scratchWords > _context.ScratchWords ? scratchWords * 2 : _context.ScratchWords;
				seenCapacity = seenCapacity > 0 || _context.SeenCapacity > 0 ? maxSeenCapacity : 0;
				_context.Dispose();
			}

			_context = new JsonValidationContext(maxDepth, scratchWords, seenCapacity, Allocator.Temp);
		}
	}
}
