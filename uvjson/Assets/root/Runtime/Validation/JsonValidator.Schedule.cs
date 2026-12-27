using System;
using Saesentsessis.Json.Schema.Jobs;
using Saesentsessis.Json.Schema.Results;
using Unity.Collections;
using Unity.Jobs;

namespace Saesentsessis.Json.Schema.Validation
{
	// One document in a job, without unsafe code for the caller
	public static unsafe partial class JsonValidator
	{
		/// <summary>Checks on a worker thread that a document is valid JSON. Call it on the main thread.</summary>
		/// <param name="utf8">The document. Keep it, and don't change it, until the job is complete.</param>
		/// <param name="result">Gets the verdict. Complete the job before you read it, and dispose it afterwards: it is yours.</param>
		/// <param name="options">Switches; <see cref="JsonValidationOptions.None"/> for the defaults.</param>
		/// <param name="maxDepth">See <see cref="JsonValidationContext.MaxDepth"/>.</param>
		/// <param name="seenCapacity">See <see cref="JsonValidationContext.SeenCapacity"/>.</param>
		/// <param name="dependsOn">A job that has to be done first, such as one that writes the document.</param>
		/// <remarks>The job makes the <see cref="JsonValidationContext"/> it needs.</remarks>
		public static JobHandle ScheduleUtf8(NativeArray<byte> utf8, NativeReference<JsonOperationResult> result,
			JsonValidationOptions options = JsonValidationOptions.None, int maxDepth = JsonValidationContext.DefaultMaxDepth,
			int seenCapacity = JsonValidationContext.DefaultSeenCapacity, JobHandle dependsOn = default)
		{
			return new ValidateArrayJob { Utf8 = utf8, Validation = new ScheduledValidation(result, options, maxDepth, seenCapacity) }.Schedule(dependsOn);
		}

		/// <inheritdoc cref="ScheduleUtf8(NativeArray{byte}, NativeReference{JsonOperationResult}, JsonValidationOptions, int, int, JobHandle)"/>
		/// <param name="utf8">The document. It isn't copied: it is pinned, so that the garbage collector doesn't move it, and a second job releases
		/// it after the validation. Don't change it until then.</param>
		public static JobHandle ScheduleUtf8(byte[] utf8, NativeReference<JsonOperationResult> result,
			JsonValidationOptions options = JsonValidationOptions.None, int maxDepth = JsonValidationContext.DefaultMaxDepth,
			int seenCapacity = JsonValidationContext.DefaultSeenCapacity, JobHandle dependsOn = default)
		{
			return SchedulePinned(new PinnedText(utf8), new ScheduledValidation(result, options, maxDepth, seenCapacity), dependsOn);
		}

		/// <inheritdoc cref="ScheduleUtf8(NativeArray{byte}, NativeReference{JsonOperationResult}, JsonValidationOptions, int, int, JobHandle)"/>
		/// <param name="utf8">The document, as a part of an array. It isn't copied: all of it is pinned, and a second job releases it after the
		/// validation. Until then, don't change it, and don't give a rented array back.</param>
		public static JobHandle ScheduleUtf8(ReadOnlyMemory<byte> utf8, NativeReference<JsonOperationResult> result,
			JsonValidationOptions options = JsonValidationOptions.None, int maxDepth = JsonValidationContext.DefaultMaxDepth,
			int seenCapacity = JsonValidationContext.DefaultSeenCapacity, JobHandle dependsOn = default)
		{
			return SchedulePinned(PinnedText.From(utf8), new ScheduledValidation(result, options, maxDepth, seenCapacity), dependsOn);
		}

		/// <inheritdoc cref="ScheduleUtf8(NativeArray{byte}, NativeReference{JsonOperationResult}, JsonValidationOptions, int, int, JobHandle)"/>
		/// <param name="utf16">The document. It isn't copied: it is pinned, so that the garbage collector doesn't move it, and a second job releases
		/// it after the validation.</param>
		public static JobHandle ScheduleUtf16(string utf16, NativeReference<JsonOperationResult> result,
			JsonValidationOptions options = JsonValidationOptions.None, int maxDepth = JsonValidationContext.DefaultMaxDepth,
			int seenCapacity = JsonValidationContext.DefaultSeenCapacity, JobHandle dependsOn = default)
		{
			return SchedulePinned(new PinnedText(utf16), new ScheduledValidation(result, options, maxDepth, seenCapacity), dependsOn);
		}

		/// <inheritdoc cref="ScheduleUtf8(NativeArray{byte}, NativeReference{JsonOperationResult}, JsonValidationOptions, int, int, JobHandle)"/>
		/// <param name="utf16">The document, as a part of a <see cref="string"/> or a char array. It isn't copied: all of it is pinned, and a second
		/// job releases it after the validation. Until then, don't change it, and don't give a rented array back.</param>
		public static JobHandle ScheduleUtf16(ReadOnlyMemory<char> utf16, NativeReference<JsonOperationResult> result,
			JsonValidationOptions options = JsonValidationOptions.None, int maxDepth = JsonValidationContext.DefaultMaxDepth,
			int seenCapacity = JsonValidationContext.DefaultSeenCapacity, JobHandle dependsOn = default)
		{
			return SchedulePinned(PinnedText.From(utf16), new ScheduledValidation(result, options, maxDepth, seenCapacity), dependsOn);
		}

		/// <summary>Checks on a worker thread that a document is valid JSON and matches a schema. Call it on the main thread.</summary>
		/// <inheritdoc cref="ScheduleUtf8(NativeArray{byte}, NativeReference{JsonOperationResult}, JsonValidationOptions, int, int, JobHandle)"/>
		/// <param name="schema">It has to be there until the job is complete.</param>
		public static JobHandle ScheduleSchemaUtf8(NativeArray<byte> utf8, in JsonSchemaView schema, NativeReference<JsonOperationResult> result,
			JsonValidationOptions options = JsonValidationOptions.None, int maxDepth = JsonValidationContext.DefaultMaxDepth,
			int seenCapacity = JsonValidationContext.DefaultSeenCapacity, JobHandle dependsOn = default)
		{
			return new ValidateArraySchemaJob
			{
				Utf8 = utf8,
				Schema = schema,
				Validation = new ScheduledValidation(result, options, maxDepth, seenCapacity)
			}.Schedule(dependsOn);
		}

		/// <summary>Checks on a worker thread that a document is valid JSON and matches a schema. Call it on the main thread.</summary>
		/// <inheritdoc cref="ScheduleUtf8(byte[], NativeReference{JsonOperationResult}, JsonValidationOptions, int, int, JobHandle)"/>
		/// <param name="schema">It has to be there until the job is complete.</param>
		public static JobHandle ScheduleSchemaUtf8(byte[] utf8, in JsonSchemaView schema, NativeReference<JsonOperationResult> result,
			JsonValidationOptions options = JsonValidationOptions.None, int maxDepth = JsonValidationContext.DefaultMaxDepth,
			int seenCapacity = JsonValidationContext.DefaultSeenCapacity, JobHandle dependsOn = default)
		{
			return SchedulePinned(new PinnedText(utf8), schema, new ScheduledValidation(result, options, maxDepth, seenCapacity), dependsOn);
		}

		/// <summary>Checks on a worker thread that a document is valid JSON and matches a schema. Call it on the main thread.</summary>
		/// <inheritdoc cref="ScheduleUtf8(ReadOnlyMemory{byte}, NativeReference{JsonOperationResult}, JsonValidationOptions, int, int, JobHandle)"/>
		/// <param name="schema">It has to be there until the job is complete.</param>
		public static JobHandle ScheduleSchemaUtf8(ReadOnlyMemory<byte> utf8, in JsonSchemaView schema, NativeReference<JsonOperationResult> result,
			JsonValidationOptions options = JsonValidationOptions.None, int maxDepth = JsonValidationContext.DefaultMaxDepth,
			int seenCapacity = JsonValidationContext.DefaultSeenCapacity, JobHandle dependsOn = default)
		{
			return SchedulePinned(PinnedText.From(utf8), schema, new ScheduledValidation(result, options, maxDepth, seenCapacity), dependsOn);
		}

		/// <summary>Checks on a worker thread that a document is valid JSON and matches a schema. Call it on the main thread.</summary>
		/// <inheritdoc cref="ScheduleUtf16(string, NativeReference{JsonOperationResult}, JsonValidationOptions, int, int, JobHandle)"/>
		/// <param name="schema">It has to be there until the job is complete.</param>
		public static JobHandle ScheduleSchemaUtf16(string utf16, in JsonSchemaView schema, NativeReference<JsonOperationResult> result,
			JsonValidationOptions options = JsonValidationOptions.None, int maxDepth = JsonValidationContext.DefaultMaxDepth,
			int seenCapacity = JsonValidationContext.DefaultSeenCapacity, JobHandle dependsOn = default)
		{
			return SchedulePinned(new PinnedText(utf16), schema, new ScheduledValidation(result, options, maxDepth, seenCapacity), dependsOn);
		}

		/// <summary>Checks on a worker thread that a document is valid JSON and matches a schema. Call it on the main thread.</summary>
		/// <inheritdoc cref="ScheduleUtf16(ReadOnlyMemory{char}, NativeReference{JsonOperationResult}, JsonValidationOptions, int, int, JobHandle)"/>
		/// <param name="schema">It has to be there until the job is complete.</param>
		public static JobHandle ScheduleSchemaUtf16(ReadOnlyMemory<char> utf16, in JsonSchemaView schema, NativeReference<JsonOperationResult> result,
			JsonValidationOptions options = JsonValidationOptions.None, int maxDepth = JsonValidationContext.DefaultMaxDepth,
			int seenCapacity = JsonValidationContext.DefaultSeenCapacity, JobHandle dependsOn = default)
		{
			return SchedulePinned(PinnedText.From(utf16), schema, new ScheduledValidation(result, options, maxDepth, seenCapacity), dependsOn);
		}

		private static JobHandle SchedulePinned(in PinnedText text, in ScheduledValidation validation, JobHandle dependsOn)
		{
			try
			{
				var job = new ValidatePinnedJob { Data = text.Data, Length = text.Length, IsUtf16 = text.IsUtf16, Validation = validation };

				return ReleaseAfter(job.Schedule(dependsOn), text);
			}
			catch
			{
				text.Release();
				throw;
			}
		}

		// Not one job for both: Unity doesn't schedule one whose view isn't assigned
		private static JobHandle SchedulePinned(in PinnedText text, in JsonSchemaView schema, in ScheduledValidation validation, JobHandle dependsOn)
		{
			try
			{
				var job = new ValidatePinnedSchemaJob
				{
					Data = text.Data,
					Length = text.Length,
					IsUtf16 = text.IsUtf16,
					Schema = schema,
					Validation = validation
				};

				return ReleaseAfter(job.Schedule(dependsOn), text);
			}
			catch
			{
				text.Release();
				throw;
			}
		}

		private static JobHandle ReleaseAfter(JobHandle validation, in PinnedText text)
		{
			if (text.IsPinned == false)
				return validation;

			var release = new ReleasePinJob { Text = text }.Schedule(validation);

			// So that the text is released soon, whether or not anybody waits for the job
			JobHandle.ScheduleBatchedJobs();

			return release;
		}
	}
}
