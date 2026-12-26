using System;
using System.Runtime.InteropServices;
using Saesentsessis.Json.Schema.Jobs;
using Saesentsessis.Json.Schema.Results;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Saesentsessis.Json.Schema.Validation
{
	/// <summary>
	/// Validates many documents at once, on all worker threads: add them, call <see cref="Schedule"/> or <see cref="Validate"/>, and read
	/// <see cref="Results"/>. Each can have its own schema.
	/// </summary>
	/// <remarks>
	/// <para>Strings and byte arrays aren't copied: they are pinned until <see cref="Clear"/> or <see cref="Dispose"/>, which wait for the job first.
	/// Without a call to either, they stay in memory for good. Native memory and schemas have to outlive the job, which is up to you.</para>
	/// <para>Everything it has is native memory, so copies are the same batch: dispose one of them. Not for use by several threads at once.</para>
	/// </remarks>
	public unsafe struct JsonBatch : IDisposable
	{
		/// <summary>With fewer bytes than this, <see cref="Validate"/> is done before the worker threads would have started.</summary>
		internal const int MinimumParallelBytes = 16 * 1024;

		private readonly JsonValidationOptions _options;
		private readonly int _maxDepth;
		private readonly int _seenCapacity;

		private NativeList<JsonPayload> _payloads;
		private NativeList<JsonOperationResult> _results;
		private NativeList<GCHandle> _pins;
		private NativeReference<JobHandle> _job;

		/// <param name="capacity">Documents to make room for. More can be added.</param>
		/// <param name="allocator"><see cref="Allocator.TempJob"/> or <see cref="Allocator.Persistent"/>: a job works with the memory.</param>
		/// <param name="options">For all documents.</param>
		/// <param name="maxDepth">See <see cref="JsonValidationContext.MaxDepth"/>.</param>
		/// <param name="seenCapacity">See <see cref="JsonValidationContext.SeenCapacity"/>, for each document.</param>
		public JsonBatch(int capacity, Allocator allocator, JsonValidationOptions options = JsonValidationOptions.None,
			int maxDepth = JsonValidationContext.DefaultMaxDepth, int seenCapacity = JsonValidationContext.DefaultSeenCapacity)
		{
			_options = options;
			_maxDepth = maxDepth;
			_seenCapacity = seenCapacity;
			_payloads = new NativeList<JsonPayload>(capacity, allocator);
			_results = new NativeList<JsonOperationResult>(capacity, allocator);
			_pins = new NativeList<GCHandle>(capacity, allocator);
			_job = new NativeReference<JobHandle>(allocator);
		}

		public bool IsCreated => _payloads.IsCreated;

		/// <summary>Documents added so far.</summary>
		public int Length => _payloads.Length;

		/// <summary>
		/// The results of the last <see cref="Schedule"/> or <see cref="Validate"/>, by the index that <c>Add</c> returned. Complete the job before you
		/// read them.
		/// </summary>
		public NativeArray<JsonOperationResult>.ReadOnly Results => _results.AsArray().AsReadOnly();

		/// <summary>Adds a document that only has to be valid JSON, and pins it.</summary>
		/// <returns>Its index in <see cref="Results"/>.</returns>
		public int Add(string json) => Add(new JsonPayload((ushort*)Pin(json, json?.Length ?? 0), json?.Length ?? 0));

		/// <summary>Adds a document that has to match <paramref name="schema"/>, and pins it.</summary>
		/// <inheritdoc cref="Add(string)" path="/returns"/>
		public int Add(string json, in JsonSchemaView schema)
		{
			return Add(new JsonPayload((ushort*)Pin(json, json?.Length ?? 0), json?.Length ?? 0, schema));
		}

		/// <inheritdoc cref="Add(string)"/>
		/// <param name="utf8">Don't change it before the job is complete.</param>
		public int Add(byte[] utf8) => Add(new JsonPayload((byte*)Pin(utf8, utf8?.Length ?? 0), utf8?.Length ?? 0));

		/// <inheritdoc cref="Add(string, in JsonSchemaView)"/>
		/// <param name="utf8">Don't change it before the job is complete.</param>
		/// <param name="schema">The schema of this document.</param>
		public int Add(byte[] utf8, in JsonSchemaView schema)
		{
			return Add(new JsonPayload((byte*)Pin(utf8, utf8?.Length ?? 0), utf8?.Length ?? 0, schema));
		}

		/// <summary>Adds a document that only has to be valid JSON. Keep the array until the job is complete.</summary>
		/// <inheritdoc cref="Add(string)" path="/returns"/>
		public int Add(NativeArray<byte> utf8) => Add(new JsonPayload(utf8));

		/// <summary>Adds a document that has to match <paramref name="schema"/>. Keep the array until the job is complete.</summary>
		/// <inheritdoc cref="Add(string)" path="/returns"/>
		public int Add(NativeArray<byte> utf8, in JsonSchemaView schema) => Add(new JsonPayload(utf8, schema));

		/// <summary>Adds a document in native memory. Keep that until the job is complete. Waits for a job that still runs.</summary>
		/// <inheritdoc cref="Add(string)" path="/returns"/>
		public int Add(in JsonPayload payload)
		{
			// It reads the list, which may move to make room
			_job.Value.Complete();
			_payloads.Add(payload);
			return _payloads.Length - 1;
		}

		/// <summary>
		/// Validates all documents on the worker threads. Adding more, or a second call, waits for the job first.
		/// </summary>
		public JobHandle Schedule(JobHandle dependsOn = default)
		{
			_job.Value.Complete();
			_job.Value = CreateJob().Schedule(dependsOn);
			return _job.Value;
		}

		/// <summary>Validates all documents before it returns, on this thread alone if they are small.</summary>
		public void Validate()
		{
			_job.Value.Complete();
			var job = CreateJob();

			if (ValidateJsonBatchJob.ByteCountOf(job.Payloads) < MinimumParallelBytes)
				job.Run();
			else
				job.Schedule().Complete();
		}

		/// <summary>Waits for the job, releases the strings and arrays, and empties the batch, to use it again.</summary>
		public void Clear()
		{
			_job.Value.Complete();
			_job.Value = default;

			for (var i = 0; i < _pins.Length; i++)
				_pins[i].Free();

			_pins.Clear();
			_payloads.Clear();
			_results.Clear();
		}

		/// <summary>Waits for the job, releases the strings and arrays, and frees the batch's own memory.</summary>
		public void Dispose()
		{
			if (IsCreated == false)
				return;

			Clear();
			_payloads.Dispose();
			_results.Dispose();
			_pins.Dispose();
			_job.Dispose();
		}

		private ValidateJsonBatchJob CreateJob()
		{
			_results.Resize(_payloads.Length, NativeArrayOptions.UninitializedMemory);

			return new ValidateJsonBatchJob
			{
				Payloads = _payloads.AsArray(),
				Results = _results.AsArray(),
				Options = _options,
				MaxDepth = _maxDepth,
				SeenCapacity = _seenCapacity
			};
		}

		// An empty array has no first element to point at
		private void* Pin(object text, int length)
		{
			if (length == 0)
				return null;

			var pin = GCHandle.Alloc(text, GCHandleType.Pinned);
			_pins.Add(pin);
			return (void*)pin.AddrOfPinnedObject();
		}
	}
}
