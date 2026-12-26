using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Jobs;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// <see cref="JsonBatch"/> and <see cref="ValidateJsonBatchJob"/>: every document gets the result that <see cref="JsonValidator"/> gives it alone,
	/// however the documents are split between the threads.
	/// </summary>
	public class BatchTests
	{
		private readonly Dictionary<string, NativeJsonSchema> _schemas = new();

		[OneTimeTearDown]
		public void DisposeSchemas()
		{
			foreach (var schema in _schemas.Values)
				schema.Dispose();
		}

		[Test]
		public void EveryDocument_GetsItsOwnResult([Values(JsonValidationOptions.None, JsonValidationOptions.RejectDuplicateKeys)] JsonValidationOptions options)
		{
			var documents = Documents();
			var expected = documents.Select(document => ValidateAlone(document, options)).ToArray();
			Assert.Greater(expected.Select(result => result.ErrorCode).Distinct().Count(), 20);

			using var batch = new JsonBatch(0, Allocator.TempJob, options);

			for (var i = 0; i < documents.Count; i++)
				Assert.AreEqual(i, Add(batch, documents[i]));

			Assert.AreEqual(documents.Count, batch.Length);

			batch.Schedule().Complete();
			AssertEqual(expected, batch.Results, documents, "Schedule");

			batch.Validate();
			AssertEqual(expected, batch.Results, documents, "Validate");
		}

		[Test]
		public unsafe void EveryBatchSize_GivesTheSame([Values(1, 7, 100000)] int batchSize)
		{
			var documents = Documents();
			var texts = documents.Select(document => new NativeArray<byte>(Encoding.UTF8.GetBytes(document.Json), Allocator.TempJob)).ToArray();
			var payloads = new NativeArray<JsonPayload>(documents.Select((document, i) => document.Schema == null
				? new JsonPayload(texts[i])
				: new JsonPayload(texts[i].AsReadOnly(), ViewOf(document.Schema))).ToArray(), Allocator.TempJob);
			var results = new NativeArray<JsonOperationResult>(documents.Count, Allocator.TempJob);

			var job = new ValidateJsonBatchJob { Payloads = payloads, Results = results };
			job.ScheduleParallel(payloads.Length, batchSize, default).Complete();
			AssertEqual(documents.Select(document => ValidateAlone(document.WithUtf16(false), JsonValidationOptions.None)).ToArray(),
				results.AsReadOnly(), documents, "Workers");

			job.Run();
			AssertEqual(documents.Select(document => ValidateAlone(document.WithUtf16(false), JsonValidationOptions.None)).ToArray(),
				results.AsReadOnly(), documents, "This thread");

			foreach (var text in texts)
				text.Dispose();

			payloads.Dispose();
			results.Dispose();
		}

		// The first documents need less room than the ones after them
		[Test]
		public void Context_GrowsWithTheDocuments()
		{
			var wide = "{ " + string.Join(", ", Enumerable.Range(0, 200).Select(i => $"\"k{i}\": #number")) + " }";
			var wideJson = "{" + string.Join(",", Enumerable.Range(0, 200).Select(i => $"\"k{i}\":{i}")) + "}";
			var manyKeys = "{" + string.Join(",", Enumerable.Range(0, 3000).Select(i => $"\"k{i}\":{i}")) + "}";
			using var batch = new JsonBatch(8, Allocator.TempJob);

			batch.Add("[1]");
			batch.Add("{\"a\":1}", ViewOf("#flexible {}"));
			batch.Add(wideJson, ViewOf(wide));
			batch.Add(manyKeys, ViewOf("#flexible {}"));
			batch.Add(manyKeys.Replace("k2999", "k7"), ViewOf("#any"));
			batch.Add("[" + wideJson + "]", ViewOf("[ " + wide + " ]"));

			// In one batch, and in as many as there are documents
			foreach (var batchSize in new[] { 6, 1 })
			{
				JobOf(batch).ScheduleParallel(6, batchSize, default).Complete();

				CollectionAssert.AreEqual(new[]
				{
					JsonOperationError.None, JsonOperationError.None, JsonOperationError.None, JsonOperationError.None,
					JsonOperationError.DuplicateObjectKey, JsonOperationError.None
				}, Codes(batch));
			}
		}

		// One thread gets them all, in the order in which each needs more than the one before
		[Test]
		public void Context_GrowsOnOneThread()
		{
			string Wide(int count) => "{ " + string.Join(", ", Enumerable.Range(0, count).Select(i => $"\"k{i}\": #number")) + " }";
			string Json(int count, int first = 0) => "{" + string.Join(",", Enumerable.Range(first, count).Select(i => $"\"k{i}\":{i}")) + "}";

			var documents = new List<Document>
			{
				new("#number", "1", true), new(Wide(65), Json(65), false), new("#flexible {}", Json(20), true), new(Wide(130), Json(130), true),
				new("#any", Json(5000), false), new(Wide(700), Json(699), false), new("#flexible {}", Json(300), true), new(Wide(700), Json(700), true),
				new(null, "[[[[1]]]]", true)
			};
			using var batch = new JsonBatch(documents.Count, Allocator.TempJob);

			foreach (var document in documents)
				Add(batch, document);

			var job = JobOf(batch);

			for (var i = 0; i < documents.Count; i++)
				Execute(ref job, i, 1);

			AssertEqual(documents.Select(document => ValidateAlone(document, JsonValidationOptions.None)).ToArray(), batch.Results, documents, "One thread");
		}

		// Smaller contexts stay in memory until the job ends, so a thread must not go back and forth between two kinds of documents
		[Test]
		public unsafe void Context_StopsGrowing([Values] bool wideFirst)
		{
			var wide = "{ " + string.Join(", ", Enumerable.Range(0, 200).Select(i => $"#optional \"k{i}\": #number")) + " }";
			using var batch = new JsonBatch(12, Allocator.TempJob);

			for (var i = 0; i < 12; i++)
				batch.Add("{\"k1\":1}", ViewOf(i % 2 == 0 == wideFirst ? wide : "#any"));

			var job = JobOf(batch);
			Execute(ref job, 0, 1);
			Execute(ref job, 1, 1);
			var grown = ContextOf(job);

			for (var i = 2; i < 12; i++)
				Execute(ref job, i, 1);

			Assert.IsTrue(grown.Stack == ContextOf(job).Stack);
			Assert.IsTrue(Codes(batch).All(code => code == JsonOperationError.None));
		}

		[Test]
		public void OneBatch_HasRoomForItsLargestDocument([Values(0, 1, 2)] int largest)
		{
			var keys = "{" + string.Join(",", Enumerable.Range(0, 1000).Select(i => $"\"{i}\":1")) + "}";
			using var batch = new JsonBatch(3, Allocator.TempJob);

			for (var i = 0; i < 3; i++)
				batch.Add(i == largest ? keys : "{\"a\":1}", ViewOf("#any"));

			JobOf(batch).Run();
			CollectionAssert.AreEqual(new[] { JsonOperationError.None, JsonOperationError.None, JsonOperationError.None }, Codes(batch));
		}

		// A batch gives short documents less room than the limit, which must not show
		[Test]
		public void SeenCapacity_IsTheSameLimitAsAlone([Values(1, 2, 3, 4, 7, 16, 17, 18, 37)] int capacity)
		{
			var documents = new List<Document>();

			foreach (var utf16 in new[] { false, true })
			{
				for (var count = 0; count < 20; count++)
				{
					var numbers = Enumerable.Range(0, count).Select(i => i.ToString()).ToArray();
					var keys = Enumerable.Range(0, count).Select(i => $"\"{(char)('a' + i)}\":1").ToArray();

					documents.Add(new Document("#unique [ #number ]", "[" + string.Join(",", numbers) + "]", utf16));
					documents.Add(new Document("#any", "{" + string.Join(",", keys) + "}", utf16));
					documents.Add(new Document("#any", string.Concat(Enumerable.Repeat("{\"\":", count)) + "1" + new string('}', count), utf16));
					documents.Add(new Document("#any", "[" + string.Join(",", Enumerable.Repeat("{\"\":{}}", count)) + "]", utf16));
					documents.Add(new Document("#unique(id) [ { \"id\": #number } ]",
						"[" + string.Join(",", numbers.Select(number => $"{{\"id\":{number}}}")) + "]", utf16));
				}
			}

			var expected = documents.Select(document => ValidateAlone(document, JsonValidationOptions.None, seenCapacity: capacity)).ToArray();
			CollectionAssert.Contains(expected.Select(result => result.ErrorCode), JsonOperationError.SeenCapacityExceeded);
			CollectionAssert.Contains(expected.Select(result => result.ErrorCode), JsonOperationError.None);
			using var batch = new JsonBatch(documents.Count, Allocator.TempJob, seenCapacity: capacity);

			foreach (var document in documents)
				Add(batch, document);

			foreach (var batchSize in new[] { 1, documents.Count })
			{
				JobOf(batch).ScheduleParallel(documents.Count, batchSize, default).Complete();
				AssertEqual(expected, batch.Results, documents, "In batches of " + batchSize);
			}
		}

		[Test]
		public void DefaultLimits_AreThoseOfAContext()
		{
			string Keys(int count) => "{" + string.Join(",", Enumerable.Range(0, count).Select(i => $"\"{i}\":1")) + "}";
			string Nested(int depth) => new string('[', depth) + new string(']', depth);

			// An object takes a place as well
			var documents = new List<Document>
			{
				new("#any", Keys(JsonValidationContext.DefaultSeenCapacity - 1), false), new("#any", Keys(JsonValidationContext.DefaultSeenCapacity), false),
				new(null, Nested(JsonValidationContext.DefaultMaxDepth), true), new(null, Nested(JsonValidationContext.DefaultMaxDepth + 1), true)
			};
			var expected = new[]
			{
				JsonOperationError.None, JsonOperationError.SeenCapacityExceeded, JsonOperationError.None, JsonOperationError.ScopeDepthLimitExceeded
			};
			using var batch = new JsonBatch(4, Allocator.TempJob);

			foreach (var document in documents)
				Add(batch, document);

			batch.Validate();
			CollectionAssert.AreEqual(expected, Codes(batch));

			// The job's own fields are 0 unless set
			var job = JobOf(batch);
			job.MaxDepth = 0;
			job.SeenCapacity = 0;
			job.Schedule().Complete();
			CollectionAssert.AreEqual(expected, Codes(batch));
		}

		[Test]
		public void Options_ReachTheValidators()
		{
			foreach (var (options, code) in new[]
			         {
				         (JsonValidationOptions.None, JsonOperationError.StringLengthOutOfRange),
				         (JsonValidationOptions.StringLengthInCodePoints, JsonOperationError.None),
				         (JsonValidationOptions.StringLengthInCodePoints | JsonValidationOptions.StringLengthInInputUnits, JsonOperationError.InvalidArguments)
			         })
			{
				using var batch = new JsonBatch(1, Allocator.TempJob, options);
				batch.Add("\"" + char.ConvertFromUtf32(0x1F600) + "\"", ViewOf("#string(max: 1)"));
				batch.Validate();

				Assert.AreEqual(code, batch.Results[0].ErrorCode, options.ToString());
			}
		}

		[Test]
		public unsafe void EveryPayload_IsWhatItWasMadeFrom()
		{
			// One char takes two bytes in UTF-8, so that the lengths differ
			const string json = "[\"\u00e9\"]";
			using var utf8 = new NativeArray<byte>(Encoding.UTF8.GetBytes(json), Allocator.TempJob);
			using var utf16 = new NativeArray<ushort>(json.Select(character => (ushort)character).ToArray(), Allocator.TempJob);
			var bytes = (byte*)utf8.GetUnsafeReadOnlyPtr();
			var units = (ushort*)utf16.GetUnsafeReadOnlyPtr();
			var strings = ViewOf("[ #string ]");
			var numbers = ViewOf("[ #number ]");

			using var batch = new JsonBatch(0, Allocator.TempJob);
			var count = 0;

			Check(new JsonPayload(utf8), 5 + 1, false, false);
			Check(new JsonPayload(utf8.AsReadOnly()), 6, false, false);
			Check(new JsonPayload(bytes, 6), 6, false, false);
			Check(new JsonPayload(units, 5), 5, true, false);
			Check(new JsonPayload(utf8, numbers), 6, false, true);
			Check(new JsonPayload(utf8.AsReadOnly(), numbers), 6, false, true);
			Check(new JsonPayload(bytes, 6, numbers), 6, false, true);
			Check(new JsonPayload(units, 5, numbers), 5, true, true);

			Assert.AreEqual(8, batch.Add(utf8));
			Assert.AreEqual(9, batch.Add(utf8, strings));
			Assert.AreEqual(10, batch.Add(utf8, numbers));
			Assert.AreEqual(11, batch.Add(new JsonPayload(bytes, -1)));
			Assert.AreEqual(12, batch.Add(new JsonPayload((ushort*)null, 3, strings)));
			batch.Validate();

			CollectionAssert.AreEqual(Enumerable.Repeat(JsonOperationError.None, 4).Concat(Enumerable.Repeat(JsonOperationError.ValueIsNotANumber, 4))
				.Concat(new[]
				{
					JsonOperationError.None, JsonOperationError.None, JsonOperationError.ValueIsNotANumber, JsonOperationError.InvalidArguments,
					JsonOperationError.InvalidArguments
				}), Codes(batch));

			void Check(JsonPayload payload, int length, bool isUtf16, bool hasSchema)
			{
				Assert.AreEqual(length, payload.Length);
				Assert.AreEqual(isUtf16, payload.IsUtf16);
				Assert.AreEqual(hasSchema, payload.HasSchema);
				Assert.AreEqual(isUtf16 ? 10 : 6, payload.ByteCount);
				Assert.AreEqual(count++, batch.Add(payload));
			}
		}

		[Test]
		public void Results_OfAnotherLength_AreFilledAsFarAsTheyGo([Values(0, 1, 5, 40)] int length)
		{
			using var batch = new JsonBatch(20, Allocator.TempJob);

			for (var i = 0; i < 20; i++)
				batch.Add("[1,]");

			// What is behind the results must stay as it is
			using var results = new NativeArray<JsonOperationResult>(60, Allocator.TempJob);
			var job = JobOf(batch);
			job.Results = results.GetSubArray(0, length);
			job.ScheduleParallel(50, 3, default).Complete(); // also further than there are payloads

			for (var i = 0; i < results.Length; i++)
				Assert.AreEqual(i < math.min(length, 20) ? JsonOperationError.InvalidValueToken : default, results[i].ErrorCode, $"Result {i}");
		}

		// A read past either end of a document crashes the run
		[Test]
		public unsafe void Documents_AreReadWithinTheirBounds()
		{
			GuardedMemory.RequireSupport();
			var documents = Documents().Where((_, i) => i % 3 == 0).ToList();
			var guards = new List<GuardedMemory>();
			using var batch = new JsonBatch(documents.Count, Allocator.TempJob);

			for (var i = 0; i < documents.Count; i++)
			{
				var document = documents[i];
				var guard = new GuardedMemory(document.Json.Length * 3 + 1);
				guards.Add(guard);
				var utf8 = Encoding.UTF8.GetBytes(document.Json);

				if (document.Utf16)
				{
					var text = i % 2 == 0 ? guard.PlaceAtEnd(document.Json) : guard.PlaceAtStart(document.Json);
					batch.Add(document.Schema == null
						? new JsonPayload(text, document.Json.Length)
						: new JsonPayload(text, document.Json.Length, ViewOf(document.Schema)));
				}
				else
				{
					var text = i % 2 == 0 ? guard.PlaceAtEnd(utf8) : guard.PlaceAtStart(utf8);
					batch.Add(document.Schema == null ? new JsonPayload(text, utf8.Length) : new JsonPayload(text, utf8.Length, ViewOf(document.Schema)));
				}
			}

			batch.Schedule().Complete();
			AssertEqual(documents.Select(document => ValidateAlone(document, JsonValidationOptions.None)).ToArray(), batch.Results, documents, "Guarded");

			foreach (var guard in guards)
				guard.Dispose();
		}

		// Temporary memory lasts until a thread is done with the whole job, so a context for each batch would add up
		[Test]
		public unsafe void Context_IsKeptBetweenBatches()
		{
			using var batch = new JsonBatch(3, Allocator.TempJob);

			for (var i = 0; i < 3; i++)
				batch.Add("{\"a\":1}", ViewOf("#flexible {}"));

			var job = JobOf(batch);
			Execute(ref job, 0, 1);
			var first = ContextOf(job);
			Execute(ref job, 1, 2);

			Assert.IsTrue(first.IsCreated);
			Assert.IsTrue(first.Stack == ContextOf(job).Stack);
			Assert.Less(first.SeenCapacity, 10, "A short document needs little room.");
		}

		[Test]
		public void Limits_ApplyToEveryDocument()
		{
			using var batch = new JsonBatch(4, Allocator.TempJob, JsonValidationOptions.AllowEmpty, maxDepth: 2, seenCapacity: 3);
			batch.Add("[[1]]");
			batch.Add("[1]");
			batch.Add("");
			batch.Add("{\"a\":1,\"b\":1,\"c\":1,\"d\":1}", ViewOf("#flexible {}"));
			batch.Add("{\"a\":1,\"b\":1}", ViewOf("#flexible {}"));
			batch.Validate();

			CollectionAssert.AreEqual(new[]
			{
				JsonOperationError.ScopeDepthLimitExceeded, JsonOperationError.None, JsonOperationError.None, JsonOperationError.SeenCapacityExceeded,
				JsonOperationError.None
			}, Codes(batch));
		}

		[Test]
		public void MissingInput_IsAnErrorOfItsOwn()
		{
			using var batch = new JsonBatch(0, Allocator.TempJob);
			batch.Add((string)null);
			batch.Add("");
			batch.Add(Array.Empty<byte>());
			batch.Add((byte[])null, ViewOf("#any"));
			batch.Add("1", default);
			batch.Add("1");
			batch.Schedule().Complete();

			CollectionAssert.AreEqual(new[]
			{
				JsonOperationError.EmptyStream, JsonOperationError.EmptyStream, JsonOperationError.EmptyStream, JsonOperationError.EmptyStream,
				JsonOperationError.InvalidSchemaView, JsonOperationError.None
			}, Codes(batch));
		}

		[Test]
		public void EmptyBatch_IsFine()
		{
			using var batch = new JsonBatch(0, Allocator.TempJob);
			batch.Schedule().Complete();
			batch.Validate();

			Assert.AreEqual(0, batch.Results.Length);
		}

		[Test]
		public unsafe void Schema_KnowsWhatItNeeds()
		{
			foreach (var (text, widest, seen) in new[]
			         {
				         ("#number", 0, false), ("{ \"a\": #number, #optional \"b\": { \"c\": #string } }", 2, false), ("{ \"a\": #any }", 1, true),
				         ("[ #flexible {} ]", 0, true), ("{ \"a\": #unique [ #number ] }", 1, true)
			         })
			{
				var view = ViewOf(text);
				var arraysOnly = new JsonSchemaView(view.Nodes, view.NodeCount, view.Properties, view.PropertyCount, view.Keys, view.KeyByteCount);

				foreach (var needs in new[] { view.Needs, arraysOnly.Needs })
				{
					Assert.AreEqual(widest, needs.WidestObject, text);
					Assert.AreEqual(seen, needs.NeedsSeenValues, text);
				}
			}
		}

		[TestCase(1, 100, 1)]
		[TestCase(64, 4224, 64)]
		[TestCase(2000, 132000, 63)]
		[TestCase(30, 160000, 1)]
		[TestCase(3, 0, 3)]
		public void BatchSize_FollowsTheBytes(int count, long bytes, int expected)
		{
			Assert.AreEqual(expected, ValidateJsonBatchJob.BatchSizeFor(count, bytes));
		}

		private static JsonOperationError[] Codes(in JsonBatch batch)
		{
			return batch.Results.ToArray().Select(result => result.ErrorCode).ToArray();
		}

		private static void AssertEqual(JsonOperationResult[] expected, NativeArray<JsonOperationResult>.ReadOnly results, List<Document> documents,
			string how)
		{
			Assert.AreEqual(expected.Length, results.Length);

			for (var i = 0; i < expected.Length; i++)
			{
				if (expected[i].Equals(results[i]) == false)
					Assert.Fail($"{how}, document {i}, schema {documents[i].Schema}: {results[i].ErrorCode} instead of {expected[i].ErrorCode}\n{documents[i].Json}");
			}
		}

		private int Add(JsonBatch batch, Document document)
		{
			if (document.Utf16)
				return document.Schema == null ? batch.Add(document.Json) : batch.Add(document.Json, ViewOf(document.Schema));

			var utf8 = Encoding.UTF8.GetBytes(document.Json);
			return document.Schema == null ? batch.Add(utf8) : batch.Add(utf8, ViewOf(document.Schema));
		}

		private JsonOperationResult ValidateAlone(Document document, JsonValidationOptions options,
			int seenCapacity = JsonValidationContext.DefaultSeenCapacity)
		{
			var view = document.Schema == null ? default : ViewOf(document.Schema);
			var context = document.Schema == null
				? new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, 0, seenCapacity, Allocator.Persistent)
				: JsonValidationContext.ForSchema(view, JsonValidationContext.DefaultMaxDepth, Allocator.Persistent, seenCapacity);
			var utf8 = Encoding.UTF8.GetBytes(document.Json);
			JsonOperationResult result;

			if (document.Schema == null && document.Utf16)
				JsonValidator.ValidateUtf16(document.Json, options, ref context, out result);
			else if (document.Schema == null)
				JsonValidator.ValidateUtf8(utf8, options, ref context, out result);
			else if (document.Utf16)
				JsonValidator.ValidateSchemaUtf16(document.Json, view, options, ref context, out result);
			else
				JsonValidator.ValidateSchemaUtf8(utf8, view, options, ref context, out result);

			context.Dispose();
			return result;
		}

		// Each with its schema and without, in both encodings, short and long
		private static List<Document> Documents()
		{
			var cases = SchemaValidationTwinTests.Cases().Select(data => ((string)data.Arguments[0], (string)data.Arguments[1]))
				.Concat(DifferentialInputs.BlockBoundaries().Where((_, i) => i % 5 == 0));
			var documents = new List<Document>();

			foreach (var (schema, json) in cases)
			{
				var utf16 = documents.Count % 4 == 0;
				documents.Add(new Document(schema, json, utf16));
				documents.Add(new Document(null, json + new string(' ', documents.Count % 3 * 80), utf16 == false));
			}

			return documents;
		}

		private JsonSchemaView ViewOf(string text)
		{
			if (_schemas.TryGetValue(text, out var schema) == false)
				_schemas.Add(text, schema = TestUtils.CompileSchema(text));

			return schema.AsView();
		}

		private static void Execute<TJob>(ref TJob job, int start, int count) where TJob : struct, IJobParallelForBatch => job.Execute(start, count);

		private static ValidateJsonBatchJob JobOf(JsonBatch batch) =>
			(ValidateJsonBatchJob)typeof(JsonBatch).GetMethod("CreateJob", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(batch, null);

		private static JsonValidationContext ContextOf(ValidateJsonBatchJob job) =>
			(JsonValidationContext)typeof(ValidateJsonBatchJob).GetField("_context", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(job);

		private readonly struct Document
		{
			public readonly string Schema;
			public readonly string Json;
			public readonly bool Utf16;

			public Document(string schema, string json, bool utf16)
			{
				Schema = schema;
				Json = json;
				Utf16 = utf16;
			}

			public Document WithUtf16(bool utf16) => new(Schema, Json, utf16);
		}
	}
}
