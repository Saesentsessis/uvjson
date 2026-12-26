using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>What <see cref="JsonBatch"/> keeps in memory and for how long, above all while its job still runs.</summary>
	public class BatchLifetimeTests
	{
		private NativeJsonSchema _schema;

		[OneTimeSetUp]
		public void CompileSchema() => _schema = TestUtils.CompileSchema("#flexible {}");

		[OneTimeTearDown]
		public void DisposeSchema() => _schema.Dispose();

		[Test]
		public void Clear_ReleasesTheStrings_AndStartsAnew()
		{
			var batch = new JsonBatch(2, Allocator.Persistent);
			batch.Add("[1]");
			batch.Add(Encoding.UTF8.GetBytes("[2]"));
			batch.Schedule();
			var pins = PinsOf(batch);

			// Waits for the job
			batch.Clear();

			Assert.AreEqual(2, pins.Length);
			Assert.IsTrue(pins.All(IsReleased));
			Assert.AreEqual(0, batch.Length);

			Assert.AreEqual(0, batch.Add("[1,]"));
			batch.Schedule();
			pins = PinsOf(batch);
			Assert.IsFalse(pins.Any(IsReleased));

			batch.Dispose();
			Assert.IsTrue(pins.All(IsReleased));
			Assert.IsFalse(batch.IsCreated);
			Assert.DoesNotThrow(() => batch.Dispose());
			Assert.DoesNotThrow(() => default(JsonBatch).Dispose());
		}

		[Test]
		public void Batch_AllocatesNoManagedMemory()
		{
			var text = "{\"a\":[1,2,3]}";
			var view = _schema.AsView();
			var batch = new JsonBatch(4, Allocator.Persistent);
			Fill();

			Assert.That(Fill, Is.Not.AllocatingGCMemory());
			batch.Dispose();

			void Fill()
			{
				batch.Clear();
				batch.Add(text);
				batch.Add(text, view);
				batch.Validate();
				batch.Schedule().Complete();
			}
		}

		[Test]
		public void Job_WaitsForTheOneBefore()
		{
			var text = new NativeArray<byte>(Encoding.UTF8.GetBytes("[1,2,3 }"), Allocator.TempJob);
			using var batch = new JsonBatch(1, Allocator.TempJob);
			batch.Add(text);

			var job = batch.Schedule(new FinishTextJob { Utf8 = text }.Schedule());
			Assert.IsFalse(job.IsCompleted);
			job.Complete();

			Assert.AreEqual(JsonOperationError.None, batch.Results[0].ErrorCode);
			text.Dispose();
		}

		[Test]
		public void SecondSchedule_WaitsForTheFirst()
		{
			using var batch = new JsonBatch(1, Allocator.TempJob);
			batch.Add("[1,]");
			var first = batch.Schedule(new WaitJob().Schedule());
			batch.Schedule().Complete();

			Assert.IsTrue(first.IsCompleted);
			Assert.AreEqual(JsonOperationError.InvalidValueToken, batch.Results[0].ErrorCode);

			batch.Schedule(new WaitJob().Schedule());
			batch.Validate();
			Assert.AreEqual(JsonOperationError.InvalidValueToken, batch.Results[0].ErrorCode);
		}

		// Strings that are released too early could move while they are read
		[Test]
		public void ClearAndDispose_WaitForARunningJob([Values] bool dispose)
		{
			var batch = new JsonBatch(2, Allocator.Persistent);
			batch.Add("[1]");
			batch.Add("{}", _schema.AsView());
			var job = batch.Schedule(new WaitJob().Schedule());
			var pins = PinsOf(batch);
			Assert.IsFalse(job.IsCompleted);
			Assert.IsFalse(pins.Any(IsReleased));

			if (dispose)
				batch.Dispose();
			else
				batch.Clear();

			Assert.IsTrue(job.IsCompleted);
			Assert.AreEqual(2, pins.Length);
			Assert.IsTrue(pins.All(IsReleased));
			batch.Dispose();
		}

		[Test]
		public void AddingWhileTheJobRuns_WaitsForIt()
		{
			var batch = new JsonBatch(8, Allocator.Persistent);
			batch.Add("[1]");
			var job = batch.Schedule(new WaitJob().Schedule());

			for (var i = 1; i < 100; i++)
				Assert.AreEqual(i, batch.Add("[2,]"));

			Assert.IsTrue(job.IsCompleted);
			Assert.AreEqual(1, batch.Results.Length);
			Assert.AreEqual(JsonOperationError.None, batch.Results[0].ErrorCode);

			batch.Validate();
			Assert.AreEqual(100, batch.Results.Length);
			Assert.AreEqual(JsonOperationError.InvalidValueToken, batch.Results[99].ErrorCode);
			var pins = PinsOf(batch);

			batch.Dispose();
			Assert.IsTrue(pins.All(IsReleased));
		}

		[Test]
		public void Copies_AreTheSameBatch()
		{
			var batch = new JsonBatch(0, Allocator.TempJob);
			var copy = batch;
			copy.Add("[1]");
			batch.Add("[1,]");
			copy.Schedule();
			batch.Validate();

			Assert.AreEqual(2, copy.Length);
			Assert.AreEqual(JsonOperationError.None, copy.Results[0].ErrorCode);
			Assert.AreEqual(JsonOperationError.InvalidValueToken, copy.Results[1].ErrorCode);
			copy.Dispose();
		}

		[Test]
		public void TwoBatches_CanRunAtOnce()
		{
			const int count = 500;
			using var valid = new JsonBatch(count, Allocator.TempJob);
			using var invalid = new JsonBatch(count, Allocator.TempJob, JsonValidationOptions.RejectDuplicateKeys);

			for (var i = 0; i < count; i++)
			{
				valid.Add($"{{\"a{i}\":1,\"b\":{{\"a{i}\":2}}}}", _schema.AsView());
				invalid.Add($"{{\"a{i}\":1,\"b\":2,\"a{i}\":3}}");
			}

			for (var round = 0; round < 20; round++)
			{
				JobHandle.CombineDependencies(valid.Schedule(), invalid.Schedule()).Complete();

				Assert.IsTrue(valid.Results.ToArray().All(result => result.ErrorCode == JsonOperationError.None));
				Assert.IsTrue(invalid.Results.ToArray().All(result => result.ErrorCode == JsonOperationError.DuplicateObjectKey));
			}
		}

		// Whoever holds the text could let go of it
		[Test]
		public void Strings_SurviveACollection()
		{
			using var batch = new JsonBatch(200, Allocator.TempJob);

			for (var i = 0; i < 200; i++)
				batch.Add(new string('[', 30) + i + new string(']', 30));

			GC.Collect();
			GC.WaitForPendingFinalizers();
			var garbage = Enumerable.Range(0, 2000).Select(i => new string('x', 60 + i % 5)).ToArray();
			batch.Validate();

			Assert.AreEqual(2000, garbage.Length);
			Assert.IsTrue(batch.Results.ToArray().All(result => result.ErrorCode == JsonOperationError.None));
		}

		private static GCHandle[] PinsOf(JsonBatch batch) =>
			((NativeList<GCHandle>)typeof(JsonBatch).GetField("_pins", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(batch)).AsArray().ToArray();

		// The copy still says that it is allocated
		private static bool IsReleased(GCHandle pin)
		{
			try
			{
				return pin.Target == null;
			}
			catch (InvalidOperationException)
			{
				return true;
			}
		}

		private struct WaitJob : IJob
		{
			public void Execute() => Thread.Sleep(100);
		}

		private struct FinishTextJob : IJob
		{
			public NativeArray<byte> Utf8;

			public void Execute()
			{
				Thread.Sleep(100);
				Utf8[6] = (byte)' ';
				Utf8[7] = (byte)']';
			}
		}
	}
}
