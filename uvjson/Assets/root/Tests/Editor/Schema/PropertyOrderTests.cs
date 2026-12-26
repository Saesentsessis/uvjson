using System.Linq;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// The schema compiler keeps each object's properties in declaration order (required first), which the two-stage
	/// validator's next-property prediction relies on, while objects with the same keys in another order still share
	/// one node.
	/// </summary>
	public class PropertyOrderTests
	{
		[Test]
		public unsafe void Properties_KeepDeclarationOrder_RequiredFirst()
		{
			using var schema = TestUtils.CompileSchema(
				"{ \"zeta\": #number, #optional \"beta\": #string, \"alpha\": #bool, #optional \"omega\": #any, " +
				"\"mid\": #decimal }");

			var view = schema.AsView();
			var root = view.Nodes[view.RootIndex];
			var properties = view.Properties + root.PropertiesStartIndex;

			Assert.AreEqual(3, root.RequiredPropertiesCount);
			Assert.AreEqual(2, root.OptionalPropertiesCount);

			var expected = new[] { "zeta", "alpha", "mid", "beta", "omega" };

			for (var i = 0; i < expected.Length; i++)
				Assert.AreEqual(Hash(expected[i]), properties[i].KeyHash, $"property {i} should be {expected[i]}");
		}

		[Test]
		public unsafe void SameKeysInAnotherOrder_ShareOneNode()
		{
			using var schema = TestUtils.CompileSchema(
				"{ \"x\": { \"a\": #number, \"b\": #string }, \"y\": { \"b\": #string, \"a\": #number } }");

			var view = schema.AsView();
			var root = view.Nodes[view.RootIndex];
			var properties = view.Properties + root.PropertiesStartIndex;

			Assert.AreEqual(properties[0].NodeIndex, properties[1].NodeIndex);
		}

		/// <summary>
		/// Every key can follow every other, in objects on both sides of the number of properties compared by text before the
		/// key is hashed: each must reach its own node, so a wrong match shows as a type mismatch.
		/// </summary>
		[Test]
		public void EveryPairOfKeys_ReachesItsOwnNodes([Values(2, 15, 16, 17, 40)] int count, [Values(false, true)] bool utf16)
		{
			// Same length and start, so only the whole text tells them apart; the limits tell the nodes apart
			var schemaText = "[ { " + string.Join(", ", Enumerable.Range(0, count).Select(i =>
				$"{(i % 3 == 1 ? "" : "#optional ")}\"key{i:D2}\": #number(min: {i}, max: {i})")) + " } ]";
			var required = Enumerable.Range(0, count).Where(i => i % 3 == 1).ToArray();
			var builder = new StringBuilder("[");

			for (var first = 0; first < count; first++)
			for (var second = 0; second < count; second++)
			{
				if (first == second)
					continue;

				var keys = new[] { first, second }.Concat(required.Where(i => i != first && i != second));
				builder.Append(builder.Length > 1 ? ",{" : "{")
					.Append(string.Join(",", keys.Select(i => $"\"key{i:D2}\":{i}")))
					.Append('}');
			}

			var document = builder.Append(']').ToString();

			using var schema = TestUtils.CompileSchema(schemaText);
			var view = schema.AsView();
			var context = JsonValidationContext.ForSchema(view, JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);
			JsonOperationResult result;

			if (utf16)
				JsonValidator.ValidateSchemaUtf16(document, view, JsonValidationOptions.None, ref context, out result);
			else
				JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(document), view, JsonValidationOptions.None,
					ref context, out result);

			context.Dispose();
			Assert.AreEqual(JsonOperationError.None, result.ErrorCode, result.ToString());
		}

		[TestCase("{\"a\":1,\"b\":\"x\",\"c\":true}", JsonOperationError.None)]
		[TestCase("{\"c\":true,\"b\":\"x\",\"a\":1}", JsonOperationError.None)]
		[TestCase("{\"a\":1,\"c\":true,\"b\":\"x\"}", JsonOperationError.None)]
		[TestCase("{\"a\":1,\"b\":\"x\",\"a\":2,\"c\":true}", JsonOperationError.DuplicateObjectKey)]
		[TestCase("{\"a\":1,\"b\":\"x\",\"b\":\"y\",\"c\":true}", JsonOperationError.DuplicateObjectKey)]
		[TestCase("{\"a\":1,\"c\":true}", JsonOperationError.MissingRequiredFields)]
		public void KeysInAndOutOfOrder_ValidateAlike(string json, JsonOperationError expected)
		{
			// Long enough for the two-stage validator, which looks at the next keys first; the step 3 one doesn't
			var document = "[" + string.Join(",", Enumerable.Repeat(json, 12)) + "]";

			using var schema = TestUtils.CompileSchema("[ { \"a\": #number, \"b\": #string, \"c\": #bool } ]");
			var view = schema.AsView();
			using var context = JsonValidationContext.ForSchema(view, JsonValidationContext.DefaultMaxDepth,
				Allocator.Persistent);
			var mutableContext = context;

			JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(document), view, JsonValidationOptions.None,
				ref mutableContext, out var utf8);
			JsonValidator.ValidateSchemaUtf16(document, view, JsonValidationOptions.None, ref mutableContext,
				out var utf16);

			Assert.AreEqual(expected, utf8.ErrorCode, "UTF-8");
			Assert.AreEqual(expected, utf16.ErrorCode, "UTF-16");
		}

		private static int Hash(string key) => StringUtils.CalculateFNV1aHash(Encoding.UTF8.GetBytes(key));
	}
}
