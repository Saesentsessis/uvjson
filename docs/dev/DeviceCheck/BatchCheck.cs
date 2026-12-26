using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Jobs;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs.LowLevel.Unsafe;
using Debug = UnityEngine.Debug;

/// <summary>Validates the same cases in batches on all worker threads, then times batches. Lines start "NEONCHECK batch".</summary>
public static unsafe class BatchCheck
{
	private const int CasesPerBatch = 4000;

	public static void Run(List<NeonCheck.Case> cases, List<NativeJsonSchema> schemas)
	{
		var mismatches = 0;
		var count = 0;
		var watch = Stopwatch.StartNew();

		foreach (var group in cases.GroupBy(c => c.Options))
		{
			var all = group.ToList();

			for (var start = 0; start < all.Count; start += CasesPerBatch)
				mismatches += Check(all.GetRange(start, Math.Min(CasesPerBatch, all.Count - start)), group.Key, schemas, start);

			count += all.Count;
		}

		Debug.Log($"NEONCHECK batch: {count} cases, {mismatches} mismatches, {JobsUtility.JobWorkerCount} workers, {watch.ElapsedMilliseconds} ms");
	}

	private static int Check(List<NeonCheck.Case> cases, JsonValidationOptions options, List<NativeJsonSchema> schemas, int start)
	{
		// Chars start at even addresses
		var text = new NativeArray<byte>(cases.Sum(c => c.Data.Length + 1 & ~1), Allocator.TempJob);
		var payloads = new NativeArray<JsonPayload>(cases.Count, Allocator.TempJob);
		var results = new NativeArray<JsonOperationResult>(cases.Count, Allocator.TempJob);
		var data = (byte*)text.GetUnsafePtr();

		for (var i = 0; i < cases.Count; i++)
		{
			var c = cases[i];
			var length = c.Data.Length;

			fixed (byte* source = c.Data)
				UnsafeUtility.MemCpy(data, source, length);

			payloads[i] = c.Kind switch
			{
				NeonCheck.Kind.StructuralUtf8 => new JsonPayload(data, length),
				NeonCheck.Kind.StructuralUtf16 => new JsonPayload((ushort*)data, length / 2),
				NeonCheck.Kind.SchemaUtf8 => new JsonPayload(data, length, schemas[c.Schema].AsView()),
				_ => new JsonPayload((ushort*)data, length / 2, schemas[c.Schema].AsView())
			};

			data += length + 1 & ~1;
		}

		new ValidateJsonBatchJob { Payloads = payloads, Results = results, Options = options }.Schedule().Complete();
		var mismatches = 0;

		for (var i = 0; i < cases.Count; i++)
		{
			var c = cases[i];
			var actual = results[i];

			if (actual.ErrorCode == c.Code && actual.CharacterIndex == c.Index && actual.ErrorMetadata == c.Metadata && actual.TokenLength == c.TokenLength)
				continue;

			if (mismatches++ < 5)
				Debug.Log($"NEONCHECK batch mismatch, case {start + i} {c.Kind}: expected {c.Code} at {c.Index}, got {actual.ErrorCode} at {actual.CharacterIndex}");
		}

		text.Dispose();
		payloads.Dispose();
		results.Dispose();
		return mismatches;
	}

	/// <summary>Best and median time of strings validated one by one, and as a batch: all of what a caller has to do.</summary>
	public static void Time()
	{
		const string small = "{\"id\": 12, \"name\": \"Good Beach\", \"tags\": [\"ex\", \"ad\"], \"ok\": true}";
		var config = "{\"v\":1," + string.Join(",", Enumerable.Range(0, 100).Select(i => $"\"feature_{i}\":{{\"on\":true,\"price\":{i * 7},\"name\":\"Level {i}\"}}")) + "}";
		var large = "[" + string.Join(",", Enumerable.Repeat(config, 200)) + "]";
		var schema = NeonCheck.Compile("#any");

		foreach (var (name, json, count) in new[]
		         {
			         ("4 x 66 B", small, 4), ("64 x 66 B", small, 64), ("2000 x 66 B", small, 2000), ("4 x 5 KB", config, 4), ("30 x 5 KB", config, 30),
			         ("500 x 5 KB", config, 500), ("8 x 1 MB", large, 8)
		         })
		{
			// Strings of their own, as they come from a server
			var documents = Enumerable.Range(0, count).Select(_ => new string(json.ToCharArray())).ToArray();
			var view = schema.AsView();
			var context = JsonValidationContext.ForSchema(view, JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);
			var batch = new JsonBatch(count, Allocator.Persistent);

			var alone = Measure(() =>
			{
				foreach (var document in documents)
					JsonValidator.ValidateUtf16(document, JsonValidationOptions.None, ref context, out _);
			});

			var aloneSchema = Measure(() =>
			{
				foreach (var document in documents)
					JsonValidator.ValidateSchemaUtf16(document, view, JsonValidationOptions.None, ref context, out _);
			});

			var together = Measure(() =>
			{
				batch.Clear();

				foreach (var document in documents)
					batch.Add(document);

				batch.Validate();
			});

			var togetherSchema = Measure(() =>
			{
				batch.Clear();

				foreach (var document in documents)
					batch.Add(document, view);

				batch.Validate();
			});

			Debug.Log($"NEONCHECK batch time {name}, us best/median: one by one {alone}, batch {together}; with #any {aloneSchema}, batch {togetherSchema}");
			batch.Dispose();
			context.Dispose();
		}

		schema.Dispose();
	}

	private static string Measure(Action action)
	{
		var times = new List<double>();
		var total = Stopwatch.StartNew();
		action();

		while (times.Count < 15 || (total.ElapsedMilliseconds < 150 && times.Count < 3000))
		{
			var start = Stopwatch.GetTimestamp();
			action();
			times.Add((Stopwatch.GetTimestamp() - start) * 1e6 / Stopwatch.Frequency);
		}

		times.Sort();
		return $"{times[0]:F1}/{times[times.Count / 2]:F1}";
	}
}
