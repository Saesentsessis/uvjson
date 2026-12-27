using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using Unity.Jobs;
using Debug = UnityEngine.Debug;

/// <summary>
/// <c>JsonValidator.Schedule...</c> and <c>NativeJsonSchema.TryCompile</c> with a string: every fifth case in a job of its own, whether pinned documents
/// are released, and how long the call takes. Lines start "NEONCHECK schedule".
/// </summary>
public static class ScheduleCheck
{
	private const int Step = 5;

	public static void Run(List<NeonCheck.Case> cases, List<NativeJsonSchema> schemas)
	{
		var watch = Stopwatch.StartNew();
		var mismatches = 0;
		var count = 0;
		var results = new NativeReference<JsonOperationResult>[256];
		var jobs = new JobHandle[results.Length];
		var pending = new List<NeonCheck.Case>();

		for (var i = 0; i < results.Length; i++)
			results[i] = new NativeReference<JsonOperationResult>(Allocator.Persistent);

		for (var i = 0; i < cases.Count; i += Step)
		{
			jobs[pending.Count] = Schedule(cases[i], schemas, results[pending.Count]);
			pending.Add(cases[i]);
			count++;

			if (pending.Count == jobs.Length || i + Step >= cases.Count)
				mismatches += Complete(pending, jobs, results);
		}

		foreach (var result in results)
			result.Dispose();

		Debug.Log($"NEONCHECK schedule: {count} cases, {mismatches} mismatches, {watch.ElapsedMilliseconds} ms");
		CheckPins();
	}

	private static JobHandle Schedule(in NeonCheck.Case c, List<NativeJsonSchema> schemas, NativeReference<JsonOperationResult> result)
	{
		return c.Kind switch
		{
			NeonCheck.Kind.StructuralUtf8 when c.Data.Length % 2 == 0 => JsonValidator.ScheduleUtf8(c.Data, result, c.Options),
			NeonCheck.Kind.StructuralUtf8 => JsonValidator.ScheduleUtf8(Part(c.Data), result, c.Options),
			NeonCheck.Kind.StructuralUtf16 => JsonValidator.ScheduleUtf16(Text(c.Data), result, c.Options),
			NeonCheck.Kind.SchemaUtf8 when c.Data.Length % 2 == 1 => JsonValidator.ScheduleSchemaUtf8(Part(c.Data), schemas[c.Schema].AsView(), result, c.Options),
			NeonCheck.Kind.SchemaUtf8 => JsonValidator.ScheduleSchemaUtf8(c.Data, schemas[c.Schema].AsView(), result, c.Options),
			_ when c.Data.Length % 4 == 0 => JsonValidator.ScheduleSchemaUtf16(("\"\"\"" + Text(c.Data) + "\"").AsMemory(3, c.Data.Length / 2), schemas[c.Schema].AsView(), result, c.Options),
			_ => JsonValidator.ScheduleSchemaUtf16(Text(c.Data), schemas[c.Schema].AsView(), result, c.Options)
		};
	}

	// Of a larger array, with a byte around it that isn't JSON
	private static ReadOnlyMemory<byte> Part(byte[] utf8)
	{
		var buffer = new byte[utf8.Length + 2];
		buffer[0] = buffer[utf8.Length + 1] = 0xFF;
		utf8.CopyTo(buffer, 1);

		return buffer.AsMemory(1, utf8.Length);
	}

	// Not through an Encoding, which replaces lone surrogates
	private static string Text(byte[] utf16) => new(MemoryMarshal.Cast<byte, char>(utf16));

	private static int Complete(List<NeonCheck.Case> cases, JobHandle[] jobs, NativeReference<JsonOperationResult>[] results)
	{
		var mismatches = 0;

		for (var i = 0; i < cases.Count; i++)
		{
			jobs[i].Complete();
			var c = cases[i];
			var actual = results[i].Value;

			if (actual.ErrorCode == c.Code && actual.CharacterIndex == c.Index && actual.ErrorMetadata == c.Metadata && actual.TokenLength == c.TokenLength)
				continue;

			if (mismatches++ < 5)
				Debug.Log($"NEONCHECK schedule mismatch {c.Kind}: expected {c.Code} at {c.Index}, got {actual.ErrorCode} at {actual.CharacterIndex}");
		}

		cases.Clear();
		return mismatches;
	}

	/// <summary>A string has to give the same schema as its UTF-8, for texts that have both.</summary>
	public static void CheckText(List<NeonCheck.SchemaCase> cases)
	{
		var mismatches = 0;
		var count = 0;

		foreach (var c in cases)
		{
			var text = Encoding.UTF8.GetString(c.Text);

			if (Encoding.UTF8.GetBytes(text).AsSpan().SequenceEqual(c.Text) == false)
				continue;

			count++;
			var first = NativeJsonSchema.TryCompile(c.Text, Allocator.Persistent, out var fromUtf8, out var error);
			var second = NativeJsonSchema.TryCompile(text, Allocator.Persistent, out var fromUtf16, out var otherError);
			var isSame = first == second && error.ErrorCode == otherError.ErrorCode;

			if (isSame && first)
				isSame = fromUtf8.Nodes.Length == fromUtf16.Nodes.Length && fromUtf8.Keys.ToArray().SequenceEqual(fromUtf16.Keys.ToArray());

			fromUtf8.Dispose();
			fromUtf16.Dispose();

			if (isSame == false && mismatches++ < 5)
				Debug.Log($"NEONCHECK schedule text mismatch: {error.ErrorCode}, {otherError.ErrorCode}; {text}");
		}

		Debug.Log($"NEONCHECK schedule: {count} schemas from strings, {mismatches} mismatches");
	}

	/// <summary>20,000 documents of 20 KB: 800 MB as strings, more than a phone would keep if they stayed pinned.</summary>
	private static void CheckPins()
	{
		const int count = 20000;
		var documents = new WeakReference[count];
		using var result = new NativeReference<JsonOperationResult>(Allocator.Persistent);
		var before = GC.GetTotalMemory(true);
		var watch = Stopwatch.StartNew();
		var valid = ScheduleMany(documents, result);
		var elapsed = watch.ElapsedMilliseconds;

		GC.Collect();
		GC.WaitForPendingFinalizers();
		GC.Collect();

		var kept = documents.Count(document => document.IsAlive);
		Debug.Log($"NEONCHECK schedule pins: {count} documents, {valid} valid, {kept} kept, {(GC.GetTotalMemory(true) - before) / 1048576.0:F1} MB more, {elapsed} ms" +
		          (valid == count && kept < 100 ? "" : ", MISMATCHES"));
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static int ScheduleMany(WeakReference[] documents, NativeReference<JsonOperationResult> result)
	{
		var valid = 0;

		for (var i = 0; i < documents.Length; i++)
		{
			var text = "[" + new string(' ', 20000) + "1]";
			documents[i] = new WeakReference(text);

			if (i % 2 == 0)
				JsonValidator.ScheduleUtf16(text, result).Complete();
			else
				JsonValidator.ScheduleUtf16(text.AsMemory(0, text.Length), result).Complete();

			valid += result.Value.ErrorCode == JsonOperationError.None ? 1 : 0;
		}

		return valid;
	}

	/// <summary>Median time of the call alone, until the job is done, and of a direct call.</summary>
	public static void Time()
	{
		var schema = NeonCheck.Compile("#any");
		using var result = new NativeReference<JsonOperationResult>(Allocator.Persistent);

		foreach (var length in new[] { 60, 5000, 100000, 1000000 })
		{
			var text = "[" + string.Concat(Enumerable.Repeat("{\"id\":12},", length / 10)) + "1]";
			var view = schema.AsView();
			var context = JsonValidationContext.ForSchema(view, JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);
			var calls = new List<double>();
			var totals = new List<double>();
			var direct = new List<double>();

			for (var i = 0; i < 200; i++)
			{
				var start = Stopwatch.GetTimestamp();
				var job = JsonValidator.ScheduleSchemaUtf16(text, view, result);
				var called = Stopwatch.GetTimestamp();
				job.Complete();
				var done = Stopwatch.GetTimestamp();
				JsonValidator.ValidateSchemaUtf16(text, view, JsonValidationOptions.None, ref context, out _);
				direct.Add(Micro(Stopwatch.GetTimestamp() - done));
				calls.Add(Micro(called - start));
				totals.Add(Micro(done - start));
			}

			Debug.Log($"NEONCHECK schedule time {text.Length} chars, us median: call {Median(calls):F1}, until done {Median(totals):F1}, directly {Median(direct):F1}");
			context.Dispose();
		}

		schema.Dispose();
	}

	private static double Micro(long ticks) => ticks * 1e6 / Stopwatch.Frequency;

	private static double Median(List<double> values)
	{
		values.Sort();
		return values[values.Count / 2];
	}
}
