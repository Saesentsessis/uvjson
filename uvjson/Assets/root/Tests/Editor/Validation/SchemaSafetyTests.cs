#if ENABLE_UNITY_COLLECTIONS_CHECKS
using System;
using System.Text;
using System.Threading;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Jobs;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>A <see cref="JsonSchemaView"/> is checked in the Editor like a read-only native array: its schema has to be there.</summary>
	public class SchemaSafetyTests
	{
		private static readonly string[] Documents = { "{}", "{\"a\":1}" + new string(' ', 200) };

		private NativeJsonSchema _schema;
		private JsonValidationContext _context;
		private NativeReference<JsonOperationResult> _result;

		[SetUp]
		public void SetUp()
		{
			_schema = TestUtils.CompileSchema("{ \"a\": #number }");
			_context = JsonValidationContext.ForSchema(_schema.AsView(), JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);
			_result = new NativeReference<JsonOperationResult>(Allocator.TempJob);
		}

		[TearDown]
		public void TearDown()
		{
			_schema.Dispose();
			_context.Dispose();
			_result.Dispose();
		}

		[Test]
		public void Validating_WithADisposedSchema_Throws()
		{
			var view = _schema.AsView();
			JsonValidator.ValidateSchemaUtf16(Documents[0], view, JsonValidationOptions.None, ref _context, out var missing);
			StringAssert.Contains("'a'", missing.ToString(Documents[0], view));
			_schema.Dispose();

			foreach (var json in Documents)
			{
				Assert.Catch<InvalidOperationException>(() => JsonValidator.ValidateSchemaUtf16(json, view, JsonValidationOptions.None, ref _context, out _));
				Assert.Catch<InvalidOperationException>(() =>
					JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(json), view, JsonValidationOptions.None, ref _context, out _));
			}

			Assert.Catch<InvalidOperationException>(() => missing.ToString(Documents[0], view));
			Assert.Catch<InvalidOperationException>(() => _ = missing.GetMissingKey(view).Length);
		}

		[Test]
		public unsafe void Scheduling_WithADisposedSchema_Throws()
		{
			var view = _schema.AsView();
			_schema.Dispose();

			fixed (char* data = "{}")
			{
				var job = new ValidateJsonSchemaUtf16Job { DataPtr = data, Length = 2, Schema = view, Context = _context, Result = _result };
				Assert.Catch<InvalidOperationException>(() => job.Schedule());
				Assert.Catch<InvalidOperationException>(() => job.Run());
			}

			using var utf8 = new NativeArray<byte>(2, Allocator.TempJob);
			var exception = Assert.Catch<InvalidOperationException>(() =>
				new OwnJob { Schema = view, Utf8 = utf8, Context = _context, Result = _result }.Schedule());
			StringAssert.Contains("OwnJob.Schema", exception.Message);
		}

		// As with a native array
		[Test]
		public void Scheduling_WithoutASchema_Throws()
		{
			using var utf8 = new NativeArray<byte>(2, Allocator.TempJob);
			var exception = Assert.Catch<InvalidOperationException>(() => new OwnJob { Utf8 = utf8, Context = _context, Result = _result }.Schedule());
			StringAssert.Contains("OwnJob.Schema", exception.Message);
		}

		[Test]
		public unsafe void Disposing_WhileAJobRuns_Throws([Values] bool ownJob)
		{
			using var utf8 = new NativeArray<byte>(Encoding.UTF8.GetBytes("{\"a\":1}"), Allocator.TempJob);
			var wait = new WaitJob().Schedule();
			var job = ownJob
				? new OwnJob { Schema = _schema.AsView(), Utf8 = utf8, Context = _context, Result = _result }.Schedule(wait)
				: new ValidateJsonSchemaUtf8Job
				{
					DataPtr = (byte*)Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(utf8), Length = utf8.Length,
					Schema = _schema.AsView(), Context = _context, Result = _result
				}.Schedule(wait);

			var exception = Assert.Catch<InvalidOperationException>(() => _schema.Dispose());
			StringAssert.Contains("Job.Schema", exception.Message);
			TestContext.WriteLine(exception.Message);

			// Nothing of it was freed
			Assert.IsTrue(_schema.IsCreated);
			job.Complete();
			Assert.AreEqual(JsonOperationError.None, _result.Value.ErrorCode);

			Assert.DoesNotThrow(() => _schema.Dispose());
		}

		[Test]
		public void Validating_WhileJobsRead_IsFine()
		{
			using var utf8 = new NativeArray<byte>(Encoding.UTF8.GetBytes("{\"a\":1}"), Allocator.TempJob);
			using var second = new NativeReference<JsonOperationResult>(Allocator.TempJob);
			using var secondContext = new JsonValidationContext(8, Allocator.TempJob);
			var view = _schema.AsView();
			var wait = new WaitJob().Schedule();
			var jobs = JobHandle.CombineDependencies(
				new OwnJob { Schema = view, Utf8 = utf8, Context = _context, Result = _result }.Schedule(wait),
				new OwnJob { Schema = view, Utf8 = utf8, Context = secondContext, Result = second }.Schedule(wait));

			using (var context = new JsonValidationContext(8, Allocator.TempJob))
			{
				var own = context;
				JsonValidator.ValidateSchemaUtf16("{\"a\":1}", view, JsonValidationOptions.None, ref own, out var result);
				Assert.AreEqual(JsonOperationError.None, result.ErrorCode);
			}

			jobs.Complete();
			Assert.AreEqual(JsonOperationError.None, _result.Value.ErrorCode);
			Assert.AreEqual(JsonOperationError.None, second.Value.ErrorCode);
		}

		[Test]
		public void Batch_WithADisposedSchema_Throws()
		{
			using var batch = new JsonBatch(2, Allocator.TempJob);
			var view = _schema.AsView();
			batch.Add("{}", view);
			_schema.Dispose();

			Assert.Catch<InvalidOperationException>(() => batch.Schedule());
			Assert.Catch<InvalidOperationException>(() => batch.Validate());
			Assert.Catch<InvalidOperationException>(() => batch.Add("{}", view));
		}

		[Test]
		public void Batch_WithADisposedText_Throws()
		{
			using var batch = new JsonBatch(2, Allocator.TempJob);
			var utf8 = new NativeArray<byte>(Encoding.UTF8.GetBytes("{\"a\":1}"), Allocator.TempJob);
			batch.Add(utf8);
			batch.Add(utf8, _schema.AsView());
			batch.Validate();
			Assert.AreEqual(JsonOperationError.None, batch.Results[1].ErrorCode);
			utf8.Dispose();

			Assert.Catch<InvalidOperationException>(() => batch.Validate());
		}

		private struct WaitJob : IJob
		{
			public void Execute() => Thread.Sleep(100);
		}

		// As users write them, with safety checks
		[BurstCompile]
		private struct OwnJob : IJob
		{
			public JsonSchemaView Schema;
			[ReadOnly] public NativeArray<byte> Utf8;
			public JsonValidationContext Context;
			public NativeReference<JsonOperationResult> Result;

			public void Execute()
			{
				JsonValidator.ValidateSchemaUtf8(Utf8, Schema, JsonValidationOptions.None, ref Context, out var result);
				Result.Value = result;
			}
		}
	}
}
#endif
