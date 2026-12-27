using System;
using System.Buffers;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary><c>JsonValidator.Schedule...</c>: one document in a job, from every kind of input.</summary>
	public class ScheduleTests
	{
		private NativeReference<JsonOperationResult> _result;

		[SetUp]
		public void SetUp() => _result = new NativeReference<JsonOperationResult>(Allocator.Persistent);

		[TearDown]
		public void TearDown() => _result.Dispose();

		#region Results

		// Short and long ones, because those over 128 units take another path
		[TestCase("{\"a\":1}", "{\"a\":\"1\"}")]
		[TestCase("", " ")]
		[TestCase("{\"a\":1,\"a\":2}", "{\"a\":[1,]}")]
		[TestCase("{\"é\":[\"日本\",\"🎮\"]}", "{\"b\":1}")]
		public void Results_AreThoseOfTheDirectCalls(params string[] documents)
		{
			using var schema = TestUtils.CompileSchema("#flexible { \"a\": #number }");
			var view = schema.AsView();

			foreach (var document in documents)
			{
				foreach (var json in new[] { document, document + new string(' ', 300) })
				{
					foreach (var options in new[] { JsonValidationOptions.None, JsonValidationOptions.AllowEmpty | JsonValidationOptions.RejectDuplicateKeys })
						CheckAll(json, view, options);
				}
			}
		}

		private void CheckAll(string json, JsonSchemaView schema, JsonValidationOptions options)
		{
			var bytes = Encoding.UTF8.GetBytes(json);
			using var array = new NativeArray<byte>(bytes, Allocator.TempJob);
			using var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);
			var shared = context;

			JsonValidator.ValidateUtf8(bytes, options, ref shared, out var expected);
			var utf8 = expected;
			Check(expected, JsonValidator.ScheduleUtf8(bytes, _result, options));
			Check(expected, JsonValidator.ScheduleUtf8(array, _result, options));

			JsonValidator.ValidateUtf16(json, options, ref shared, out expected);
			var utf16 = expected;
			Check(expected, JsonValidator.ScheduleUtf16(json, _result, options));

			JsonValidator.ValidateSchemaUtf8(bytes, schema, options, ref shared, out expected);
			var schemaUtf8 = expected;
			Check(expected, JsonValidator.ScheduleSchemaUtf8(bytes, schema, _result, options));
			Check(expected, JsonValidator.ScheduleSchemaUtf8(array, schema, _result, options));

			JsonValidator.ValidateSchemaUtf16(json, schema, options, ref shared, out expected);
			Check(expected, JsonValidator.ScheduleSchemaUtf16(json, schema, _result, options));

			CheckParts(json, bytes, schema, options, utf8, utf16, schemaUtf8, expected);
		}

		private void Check(JsonOperationResult expected, JobHandle job)
		{
			job.Complete();
			Assert.AreEqual(expected, _result.Value);
			_result.Value = JsonOperationResultOf(JsonOperationError.InvalidContext);
		}

		// So that a job that writes nothing is noticed
		private static JsonOperationResult JsonOperationResultOf(JsonOperationError error)
		{
			JsonValidationContext context = default;
			JsonValidator.ValidateUtf16("1", JsonValidationOptions.None, ref context, out var result);
			Assert.AreEqual(error, result.ErrorCode);

			return result;
		}

		// The rest of the array or string isn't JSON, so reading a unit too many or at the wrong place is noticed
		private void CheckParts(string json, byte[] bytes, JsonSchemaView schema, JsonValidationOptions options, JsonOperationResult utf8,
			JsonOperationResult utf16, JsonOperationResult schemaUtf8, JsonOperationResult schemaUtf16)
		{
			foreach (var start in new[] { 0, 1, 7 })
			{
				var before = new string('"', start);
				var text = before + json + "\"\"\"";
				var chars = text.ToCharArray().AsMemory(start, json.Length);
				var buffer = Encoding.UTF8.GetBytes(before).Concat(bytes).Concat(new byte[] { 0xFF, 0xFF, 0xFF }).ToArray().AsMemory(start, bytes.Length);
				var part = text.AsMemory(start, json.Length);

				Check(utf8, JsonValidator.ScheduleUtf8(buffer, _result, options));
				Check(utf16, JsonValidator.ScheduleUtf16(part, _result, options));
				Check(utf16, JsonValidator.ScheduleUtf16(chars, _result, options));
				Check(schemaUtf8, JsonValidator.ScheduleSchemaUtf8(buffer, schema, _result, options));
				Check(schemaUtf16, JsonValidator.ScheduleSchemaUtf16(part, schema, _result, options));
				Check(schemaUtf16, JsonValidator.ScheduleSchemaUtf16(chars, schema, _result, options));

				using var ownBytes = new CountingMemory<byte>(buffer.ToArray());
				using var ownChars = new CountingMemory<char>(part.ToArray());
				Check(utf8, JsonValidator.ScheduleUtf8(ownBytes.Memory, _result, options));
				Check(schemaUtf16, JsonValidator.ScheduleSchemaUtf16(ownChars.Memory, schema, _result, options));
				ownBytes.AssertReleased(bytes.Length > 0 ? 1 : 0);
				ownChars.AssertReleased(json.Length > 0 ? 1 : 0);
			}
		}

		[Test]
		public void MissingDocuments_AreEmpty()
		{
			using var schema = TestUtils.CompileSchema("#any");

			JsonValidator.ScheduleUtf8((byte[])null, _result).Complete();
			Assert.AreEqual(JsonOperationError.EmptyStream, _result.Value.ErrorCode);
			JsonValidator.ScheduleSchemaUtf16((string)null, schema.AsView(), _result).Complete();
			Assert.AreEqual(JsonOperationError.EmptyStream, _result.Value.ErrorCode);
			JsonValidator.ScheduleUtf8(ReadOnlyMemory<byte>.Empty, _result).Complete();
			Assert.AreEqual(JsonOperationError.EmptyStream, _result.Value.ErrorCode);
			JsonValidator.ScheduleUtf16("abc".AsMemory(1, 0), _result).Complete();
			Assert.AreEqual(JsonOperationError.EmptyStream, _result.Value.ErrorCode);
			JsonValidator.ScheduleUtf16("", _result, JsonValidationOptions.AllowEmpty).Complete();
			Assert.AreEqual(JsonOperationError.None, _result.Value.ErrorCode);
		}

		[Test]
		public void Limits_AreUsed()
		{
			// The open array takes one place too
			using var schema = TestUtils.CompileSchema("#unique [ #number ]");

			JsonValidator.ScheduleUtf16("[[[1]]]", _result, maxDepth: 3).Complete();
			Assert.AreEqual(JsonOperationError.ScopeDepthLimitExceeded, _result.Value.ErrorCode);
			JsonValidator.ScheduleUtf16("[[[1]]]", _result, maxDepth: 4).Complete();
			Assert.AreEqual(JsonOperationError.None, _result.Value.ErrorCode);

			JsonValidator.ScheduleSchemaUtf16("[1,2,3]", schema.AsView(), _result, seenCapacity: 3).Complete();
			Assert.AreEqual(JsonOperationError.SeenCapacityExceeded, _result.Value.ErrorCode);
			JsonValidator.ScheduleSchemaUtf16("[1,2,3]", schema.AsView(), _result, seenCapacity: 4).Complete();
			Assert.AreEqual(JsonOperationError.None, _result.Value.ErrorCode);
		}

		// More than 64 properties need scratch memory, for every object that is open
		[Test]
		public void WideObjects_HaveScratch()
		{
			var keys = new StringBuilder();

			for (var i = 0; i < 100; i++)
				keys.Append(i == 0 ? "" : ",").Append($"\"k{i}\":VALUE");

			using var schema = TestUtils.CompileSchema("[ {" + keys.ToString().Replace("VALUE", "#number") + "} ]");
			JsonValidator.ScheduleSchemaUtf16("[{" + keys.ToString().Replace("VALUE", "1") + "}]", schema.AsView(), _result).Complete();

			Assert.AreEqual(JsonOperationError.None, _result.Value.ErrorCode);
		}

		[Test]
		public void EarlierJobs_AreWaitedFor()
		{
			using var utf8 = new NativeArray<byte>(1001, Allocator.TempJob);
			var writing = new WriteJob { Utf8 = utf8 }.Schedule();

			JsonValidator.ScheduleUtf8(utf8, _result, dependsOn: writing).Complete();
			Assert.AreEqual(JsonOperationError.None, _result.Value.ErrorCode);
		}

		[BurstCompile]
		private struct WriteJob : IJob
		{
			public NativeArray<byte> Utf8;

			public void Execute()
			{
				for (var i = 0; i < Utf8.Length; i++)
					Utf8[i] = (byte)(i == 0 ? '[' : i == Utf8.Length - 1 ? ']' : i % 2 == 1 ? '1' : ',');
			}
		}

		#endregion

		#region Memory

		// Nobody completes the job here
		[Test]
		public void PinnedDocuments_AreReleased_WithoutComplete()
		{
			using var schema = TestUtils.CompileSchema("[ #number ]");
			var documents = new WeakReference[6];
			var jobs = ScheduleAll(documents, schema.AsView(), false);

			for (var i = 0; i < 2000 && jobs.IsCompleted == false; i++)
				Thread.Sleep(1);

			Assert.IsTrue(jobs.IsCompleted, "The jobs didn't start by themselves.");
			AssertCollected(documents);
			jobs.Complete();
		}

		[Test]
		public void PinnedDocuments_AreReleased_IfSchedulingThrows()
		{
#if ENABLE_UNITY_COLLECTIONS_CHECKS
			var documents = new WeakReference[3];
			ScheduleAll(documents, default, true);
			AssertCollected(documents);
#else
			Assert.Ignore("Only the safety checks throw.");
#endif
		}

		[Test]
		public void OwnMemory_IsReleased_IfSchedulingThrows()
		{
#if ENABLE_UNITY_COLLECTIONS_CHECKS
			using var memory = new CountingMemory<byte>(new byte[10]);

			Assert.Catch<Exception>(() => JsonValidator.ScheduleSchemaUtf8(memory.Memory, default, _result));
			memory.AssertReleased(1);
#else
			Assert.Ignore("Only the safety checks throw.");
#endif
		}

		private JobHandle _last;

		// Not inlined, so that no local keeps the documents
		[MethodImpl(MethodImplOptions.NoInlining)]
		private JobHandle ScheduleAll(WeakReference[] documents, JsonSchemaView schema, bool throws)
		{
			_last = default;
			var utf8 = Encoding.UTF8.GetBytes("[" + new string(' ', 5000) + "1]");
			var other = (byte[])utf8.Clone();
			var utf16 = Encoding.UTF8.GetString(utf8);
			documents[0] = new WeakReference(utf8);
			documents[1] = new WeakReference(utf16);
			documents[2] = new WeakReference(other);

			if (throws)
			{
				var disposed = new NativeReference<JsonOperationResult>(Allocator.TempJob);
				disposed.Dispose();
				Assert.Catch<Exception>(() => JsonValidator.ScheduleSchemaUtf8(utf8, schema, _result));
				Assert.Catch<Exception>(() => JsonValidator.ScheduleSchemaUtf16(utf16, schema, _result));
				Assert.Catch<Exception>(() => JsonValidator.ScheduleUtf8(other, disposed));

				return default;
			}

			_last = JsonValidator.ScheduleSchemaUtf8(utf8, schema, _result);
			_last = JsonValidator.ScheduleSchemaUtf16(utf16, schema, _result, dependsOn: _last);
			_last = JsonValidator.ScheduleUtf8(other, _result, dependsOn: _last);

			var array = (byte[])utf8.Clone();
			var chars = utf16.ToCharArray();
			var text = new string(chars);
			documents[3] = new WeakReference(array);
			documents[4] = new WeakReference(chars);
			documents[5] = new WeakReference(text);
			_last = JsonValidator.ScheduleUtf8(array.AsMemory(1, 100), _result, dependsOn: _last);
			_last = JsonValidator.ScheduleUtf16(chars.AsMemory(1, 100), _result, dependsOn: _last);
			_last = JsonValidator.ScheduleSchemaUtf16(text.AsMemory(1, 100), schema, _result, dependsOn: _last);

			return _last;
		}

		// Unity's collector looks for references on the stack without knowing what is one, so a single object can stay by chance
		private static void AssertCollected(WeakReference[] documents)
		{
			ClearStack();
			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();

			// So that each kind of input is checked by a pair of documents at least
			Assert.LessOrEqual(documents.Count(document => document.IsAlive), documents.Length / 3);
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static unsafe void ClearStack()
		{
			var bytes = stackalloc byte[16384];
			UnsafeUtility.MemClear(bytes, 16384);
		}

		// Many at once: the garbage collector runs while the jobs read
		[Test]
		public void ManyDocuments_StayInPlace()
		{
			const int count = 300;
			var results = new NativeReference<JsonOperationResult>[count];
			var jobs = new NativeArray<JobHandle>(count, Allocator.Temp);

			for (var i = 0; i < count; i++)
			{
				results[i] = new NativeReference<JsonOperationResult>(Allocator.TempJob);
				var text = "[" + string.Join(",", new string('7', i % 9 + 1), new string('8', 5)) + new string(' ', 3000) + (i % 3 == 0 ? "?" : "]");
				jobs[i] = i % 2 == 0 ? JsonValidator.ScheduleUtf16(text, results[i]) : JsonValidator.ScheduleUtf8(Encoding.UTF8.GetBytes(text), results[i]);

				if (i % 50 == 0)
					GC.Collect();
			}

			JobHandle.CompleteAll(jobs);

			for (var i = 0; i < count; i++)
			{
				Assert.AreEqual(i % 3 == 0 ? JsonOperationError.InvalidArrayContinuation : JsonOperationError.None, results[i].Value.ErrorCode);
				results[i].Dispose();
			}

			jobs.Dispose();
		}

#if ENABLE_UNITY_COLLECTIONS_CHECKS
		// What the pointers of the older jobs can't do
		[Test]
		public void DisposingInputs_WhileTheJobRuns_Throws()
		{
			var schema = TestUtils.CompileSchema("#any");
			var utf8 = new NativeArray<byte>(Encoding.UTF8.GetBytes("[1]"), Allocator.TempJob);
			var job = JsonValidator.ScheduleSchemaUtf8(utf8, schema.AsView(), _result);

			Assert.Catch<InvalidOperationException>(() => utf8.Dispose());
			Assert.Catch<InvalidOperationException>(() => utf8[0] = 1);
			Assert.Catch<InvalidOperationException>(() => schema.Dispose());
			Assert.Catch<InvalidOperationException>(() => _ = _result.Value);

			job.Complete();
			utf8.Dispose();
			schema.Dispose();
			Assert.AreEqual(JsonOperationError.None, _result.Value.ErrorCode);
		}

		// The job that is returned is the second one, and still the first has to be done
		[Test]
		public void PinnedDocuments_ProtectTheSchemaToo()
		{
			var schema = TestUtils.CompileSchema("#any");
			var job = JsonValidator.ScheduleSchemaUtf16("[1]", schema.AsView(), _result);

			Assert.Catch<InvalidOperationException>(() => schema.Dispose());
			job.Complete();
			schema.Dispose();
			Assert.AreEqual(JsonOperationError.None, _result.Value.ErrorCode);
		}
#endif

		#endregion

		/// <summary>Memory that is neither an array nor a string for others, as a package for native memory may have it.</summary>
		private sealed unsafe class CountingMemory<T> : MemoryManager<T> where T : unmanaged
		{
			private readonly T* _data;
			private readonly int _length;
			private int _pins;
			private int _unpins;

			public CountingMemory(T[] content)
			{
				_length = content.Length;
				_data = (T*)UnsafeUtility.Malloc(Math.Max(_length, 1) * sizeof(T), 16, Allocator.Persistent);
				content.CopyTo(GetSpan());
			}

			public void AssertReleased(int count)
			{
				Assert.AreEqual(count, _pins);
				Assert.AreEqual(count, _unpins);
			}

			public override Span<T> GetSpan() => new(_data, _length);

			public override MemoryHandle Pin(int elementIndex = 0)
			{
				Interlocked.Increment(ref _pins);
				return new MemoryHandle(_data + elementIndex, default, this);
			}

			// On a worker thread
			public override void Unpin() => Interlocked.Increment(ref _unpins);

			protected override void Dispose(bool disposing) => UnsafeUtility.Free(_data, Allocator.Persistent);
		}
	}
}
