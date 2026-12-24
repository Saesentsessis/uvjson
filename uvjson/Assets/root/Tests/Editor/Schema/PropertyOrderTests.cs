using System.Linq;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Utils;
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
				"{ \"zeta\": #number, #optional \"beta\": #string, \"alpha\": #bool, #optional \"omega\": #null, " +
				"\"mid\": #decimal }");

			var view = schema.AsView();
			var root = view.Nodes[view.RootIndex];
			var properties = view.Properties + root.PropertiesStartIndex;

			Assert.AreEqual(3, root.RequiredPropertiesCount);
			Assert.AreEqual(2, root.OptionalPropertiesCount);

			var expected = new[] { "zeta", "alpha", "mid", "beta", "omega" };

			for (var i = 0; i < expected.Length; i++)
				Assert.AreEqual(Hash(expected[i]), properties[i].GetHashCode(), $"property {i} should be {expected[i]}");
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

		[TestCase("{\"a\":1,\"b\":\"x\",\"c\":true}", JsonOperationError.None)]
		[TestCase("{\"c\":true,\"b\":\"x\",\"a\":1}", JsonOperationError.None)]
		[TestCase("{\"a\":1,\"c\":true,\"b\":\"x\"}", JsonOperationError.None)]
		[TestCase("{\"a\":1,\"b\":\"x\",\"a\":2,\"c\":true}", JsonOperationError.DuplicateObjectKey)]
		[TestCase("{\"a\":1,\"b\":\"x\",\"b\":\"y\",\"c\":true}", JsonOperationError.DuplicateObjectKey)]
		[TestCase("{\"a\":1,\"c\":true}", JsonOperationError.MissingRequiredFields)]
		public void KeysInAndOutOfOrder_ValidateAlike(string json, JsonOperationError expected)
		{
			// Long enough for the two-stage validator, which predicts the next key; the step 3 one doesn't
			var document = "[" + string.Join(",", Enumerable.Repeat(json, 12)) + "]";

			using var schema = TestUtils.CompileSchema("[ { \"a\": #number, \"b\": #string, \"c\": #bool } ]");
			var view = schema.AsView();
			using var context = JsonValidationContext.ForSchema(view, JsonValidationContext.DefaultMaxDepth,
				Allocator.Temp);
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
