using System.Linq;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Saesentsessis.Json.Schema.Validation.Core.Duplicates;
using Unity.Collections;
using Random = System.Random;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// Undeclared keys of objects that repeat (<see cref="JsonRememberedObjects"/>): comparing them with an earlier object must
	/// neither hide a duplicate nor invent one.
	/// </summary>
	public unsafe class RepeatedObjectTests
	{
		// At a key that follows the ones compared, among them, and in objects that begin the same around it
		[TestCase("[{'a':1,'b':2},{'a':1,'b':2,'a':3}]", 28)]
		[TestCase("[{'a':1,'b':2},{'a':1,'a':2}]", 22)]
		[TestCase("[{'a':1,'b':2,'c':3},{'a':1,'b':2,'b':3}]", 34)]
		[TestCase("[{'a':1,'b':2},{'a':{'a':1,'b':2},'b':{'a':1},'b':3}]", 46)]
		[TestCase("[{'a':1,'b':2},{'a':{'a':1,'c':2},'b':{'a':1,'c':2,'c':1}}]", 51)]
		[TestCase("[{'a':1,'b':2},{'a':1,'b':2},{'a':1,'c':2,'a':1}]", 42)]
		public void Duplicate(string json, int index) => AssertAll(json.Replace((char)39, '"'), index);

		[TestCase("[{'a':1,'b':2},{'a':1,'b':2},{'a':1},{'b':1,'a':2},{'a':1,'b':2,'c':3},{'a':1,'b':2}]")]
		[TestCase("[{'a':{'a':{'a':1,'b':2},'b':2},'b':2},{'a':{'b':{'a':1,'b':2},'a':2},'c':2,'b':2}]")]
		[TestCase("[{'ab':1,'abc':2},{'ab':1,'ab ':2},{'ab':1,'a':2},{'ab':1,'abc':2,'abcd':3}]")]
		public void Distinct(string json) => AssertAll(json.Replace((char)39, '"'), -1);

		// With one context for all of them, so that nothing of the document before may be left
		[Test]
		public void RandomDocuments([Values(1, 2, 3, 4)] int seed)
		{
			var random = new Random(seed);
			var duplicates = 0;
			const int count = 400;

			using var schema = TestUtils.CompileSchema("[ #flexible {} ]");
			var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);

			try
			{
				for (var n = 0; n < count; n++)
				{
					var json = RepeatedObjects.Document(random, out var duplicate);
					duplicates += duplicate < 0 ? 0 : 1;
					AssertDuplicate(json, duplicate, schema.AsView(), ref context);
				}
			}
			finally
			{
				context.Dispose();
			}

			Assert.Greater(duplicates, count / 40);
			Assert.Less(duplicates, count / 2);
		}

		// The positions of the first document's keys are those of the second one's: compared with itself, any key is the same
		[Test]
		public void PositionsOfTheDocumentBefore_AreForgotten()
		{
			using var schema = TestUtils.CompileSchema("[ #flexible {} ]");
			var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);
			var spaces = new string(' ', JsonValidator.TwoStageMinimumLength);

			try
			{
				for (var n = 0; n < 3; n++)
				{
					AssertDuplicate("[{\"a\":1,\"b\":2},{\"a\":1,\"b\":2}]" + spaces, -1, schema.AsView(), ref context);
					AssertDuplicate("[{\"a\":1,\"a\":2},{\"a\":1,\"b\":2}]" + spaces, 8, schema.AsView(), ref context);
				}
			}
			finally
			{
				context.Dispose();
			}
		}

		private static void AssertAll(string json, int duplicate)
		{
			using var schema = TestUtils.CompileSchema("[ #flexible {} ]");
			var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);

			try
			{
				AssertDuplicate(json, duplicate, schema.AsView(), ref context);
				AssertDuplicate(json + new string(' ', JsonValidator.TwoStageMinimumLength), duplicate, schema.AsView(), ref context);
			}
			finally
			{
				context.Dispose();
			}
		}

		private static void AssertDuplicate(string json, int duplicate, in JsonSchemaView schema,
			ref JsonValidationContext context)
		{
			var utf8 = Encoding.UTF8.GetBytes(json);
			var utf8Index = duplicate < 0 ? 0 : Encoding.UTF8.GetByteCount(json.Substring(0, duplicate));

			JsonValidator.ValidateSchemaUtf8(utf8, schema, JsonValidationOptions.None, ref context, out var result);
			AssertResult(result, duplicate, utf8Index, json);
			JsonValidator.ValidateSchemaUtf16(json, schema, JsonValidationOptions.None, ref context, out result);
			AssertResult(result, duplicate, duplicate, json);
			JsonValidator.ValidateUtf8(utf8, JsonValidationOptions.RejectDuplicateKeys, ref context, out result);
			AssertResult(result, duplicate, utf8Index, json);
			JsonValidator.ValidateUtf16(json, JsonValidationOptions.RejectDuplicateKeys, ref context, out result);
			AssertResult(result, duplicate, duplicate, json);
		}

		private static void AssertResult(in JsonOperationResult result, int duplicate, int index, string json)
		{
			var isRight = duplicate < 0
				? result.ErrorCode == JsonOperationError.None
				: result.ErrorCode == JsonOperationError.DuplicateObjectKey && result.CharacterIndex == index;

			if (isRight == false)
				Assert.Fail($"Expected {(duplicate < 0 ? "no duplicate" : $"a duplicate at {index}")}, got {result}: {json}");
		}

		// A matched object takes no room in the set, so what doesn't fit is reported by the keys that need it
		[Test]
		public void FullSet_IsReportedAtTheKeyThatNeedsRoom()
		{
			using var schema = TestUtils.CompileSchema("[ #flexible {} ]");
			var context = new JsonValidationContext(8, 0, 4, Allocator.Persistent);
			var spaces = new string(' ', JsonValidator.TwoStageMinimumLength);

			// 3 keys fit, with the scope. The fourth of the last object needs room for itself and the 3 before it
			var fitting = "[" + string.Join(",", Enumerable.Repeat("{\"a\":1,\"b\":2,\"c\":3}", 5));

			try
			{
				JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(fitting + "]" + spaces), schema.AsView(),
					JsonValidationOptions.None, ref context, out var result);
				Assert.AreEqual(JsonOperationError.None, result.ErrorCode);

				var json = fitting + ",{\"a\":1,\"b\":2,\"c\":3,\"d\":4}]" + spaces;
				JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(json), schema.AsView(), JsonValidationOptions.None,
					ref context, out result);
				Assert.AreEqual(JsonOperationError.SeenCapacityExceeded, result.ErrorCode);
				Assert.AreEqual(json.IndexOf("\"d\""), result.CharacterIndex);
			}
			finally
			{
				context.Dispose();
			}
		}

		#region Remembered objects alone

		[Test]
		public void Slot_IsGivenUpWhenMostObjectsDiffer()
		{
			using var context = new JsonValidationContext(1, 0, 1000, Allocator.Persistent);
			ref var remembered = ref context.SeenSet->Remembered;
			var keys = stackalloc int[] { 10, 20, 30 };
			remembered.Forget();

			// All different: given up at the sixth
			for (var n = 1; n <= 6; n++)
			{
				Assert.AreEqual(n > 1 ? 3 : 0, remembered.KeysOf(remembered.Find(5))[0], "object " + n);
				remembered.Remember(5, keys, 3);
			}

			// For good, until the next input
			for (var n = 0; n < 1000; n++)
			{
				Assert.AreEqual(0, remembered.KeysOf(remembered.Find(5))[0]);
				remembered.Remember(5, keys, 3);
			}

			// Others aren't affected
			remembered.Find(6);
			remembered.Remember(6, keys, 2);
			Assert.AreEqual(2, remembered.KeysOf(remembered.Find(6))[0]);

			remembered.Forget();
			Assert.AreEqual(0, remembered.KeysOf(remembered.Find(5))[0]);
			remembered.Remember(5, keys, 3);
			Assert.AreEqual(3, remembered.KeysOf(remembered.Find(5))[0]);
			Assert.AreEqual(20, remembered.KeysOf(remembered.Find(5))[2]);
			Assert.AreEqual(0, remembered.KeysOf(remembered.Find(6))[0]);
		}

		// Half of the objects differ, long after the counts have reached their limit
		[Test]
		public void Slot_IsKeptWhenEnoughObjectsAreTheSame()
		{
			using var context = new JsonValidationContext(1, 0, 100000, Allocator.Persistent);
			ref var remembered = ref context.SeenSet->Remembered;
			var keys = stackalloc int[] { 1 };
			remembered.Forget();

			for (var n = 0; n < 5000; n++)
			{
				var isKnown = remembered.KeysOf(remembered.Find(200))[0] == 1;
				Assert.AreEqual(n > 0, isKnown, "object " + n);

				if (n % 2 == 0)
					remembered.Remember(200, keys, 1);
			}
		}

		[Test]
		public void Room_IsNeverExceeded([Values(0, 1, 5, 200)] int capacity)
		{
			using var context = new JsonValidationContext(1, 0, capacity, Allocator.Persistent);
			ref var remembered = ref context.SeenSet->Remembered;
			var keys = stackalloc int[JsonRememberedObjects.MostKeys + 1];
			var room = capacity * 2;
			var first = remembered.KeysOf(0);
			remembered.Forget();

			for (var slot = 0; slot < 256; slot++)
			{
				var count = slot % (JsonRememberedObjects.MostKeys + 2);
				remembered.Find(slot);
				remembered.Remember(slot, keys, count);

				var known = remembered.KeysOf(remembered.Find(slot));
				Assert.IsTrue(known[0] == count || known[0] == 0);
				Assert.LessOrEqual(known + known[0] - first, room);
			}
		}

		#endregion
	}
}
