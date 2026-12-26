using System.Linq;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// The schema validator's seen-set: duplicate keys, required properties beyond the first 64-bit word, and the
	/// context scratch that objects wider than 64 properties need.
	/// </summary>
	public class SeenSetTests
	{
		private const int Depth = JsonValidationContext.DefaultMaxDepth;

		[TestCase(64, 0)]
		[TestCase(65, 2 * Depth)]
		[TestCase(128, 2 * Depth)]
		[TestCase(129, 3 * Depth)]
		public void ScratchWordsFor_SizesWideObjectsOnly(int propertyCount, int expectedWords)
		{
			using var schema = TestUtils.CompileSchema(ObjectSchema(propertyCount, 0));

			Assert.AreEqual(expectedWords, JsonValidationContext.ScratchWordsFor(schema.AsView(), Depth));
		}

		[TestCase(64)]
		[TestCase(70)]
		[TestCase(130)]
		public void AllProperties_InAnyOrder_AreValid(int propertyCount)
		{
			var keys = Enumerable.Range(0, propertyCount).Reverse();

			Assert.AreEqual(JsonOperationError.None, Validate(ObjectSchema(propertyCount, 0), ObjectJson(keys)));
		}

		[TestCase(64, 63)]
		[TestCase(70, 0)]
		[TestCase(70, 63)]
		[TestCase(70, 64)]
		[TestCase(70, 69)]
		[TestCase(130, 128)]
		public void AnyMissingRequiredProperty_IsReported(int propertyCount, int missing)
		{
			var keys = Enumerable.Range(0, propertyCount).Where(i => i != missing);

			Assert.AreEqual(JsonOperationError.MissingRequiredFields,
				Validate(ObjectSchema(propertyCount, 0), ObjectJson(keys)));
		}

		[TestCase(10, 3)]
		[TestCase(70, 3)]
		[TestCase(70, 66)]
		public void DuplicateKey_IsReported(int propertyCount, int duplicate)
		{
			var keys = Enumerable.Range(0, propertyCount).Append(duplicate);

			Assert.AreEqual(JsonOperationError.DuplicateObjectKey,
				Validate(ObjectSchema(propertyCount, 0), ObjectJson(keys)));
		}

		[Test]
		public void OptionalPropertiesBeyondTheFirstWord_MayBeAbsent()
		{
			// 60 required, 20 optional: optional bits 60-79 cross the word boundary
			var schema = ObjectSchema(60, 20);

			Assert.AreEqual(JsonOperationError.None, Validate(schema, ObjectJson(Enumerable.Range(0, 60))));
			Assert.AreEqual(JsonOperationError.None, Validate(schema, ObjectJson(Enumerable.Range(0, 80).Reverse())));
			Assert.AreEqual(JsonOperationError.DuplicateObjectKey,
				Validate(schema, ObjectJson(Enumerable.Range(0, 80).Append(75))));
		}

		[Test]
		public void NestedWideObjects_StackTheirScratch()
		{
			// A wide object whose last property is the same wide object, three levels deep
			var properties = string.Join(", ", Enumerable.Range(0, 69).Select(i => $"\"p{i}\": #number"));
			var schema = $"{{ \"Node\": #anchor(Node) {{ {properties}, #optional \"child\": #ref(Node) }} }}";

			var leaf = ObjectJson(Enumerable.Range(0, 69));
			var middle = leaf.Insert(leaf.Length - 1, ", \"child\": " + leaf);
			var root = "{\"Node\": " + leaf.Insert(leaf.Length - 1, ", \"child\": " + middle) + "}";

			Assert.AreEqual(JsonOperationError.None, Validate(schema, root));
		}

		[Test]
		public void WideObject_WithoutScratch_FailsWithScratchCapacityExceeded()
		{
			using var schema = TestUtils.CompileSchema(ObjectSchema(70, 0));
			var json = Encoding.UTF8.GetBytes(ObjectJson(Enumerable.Range(0, 70)));
			var context = new JsonValidationContext(Depth, Allocator.Persistent);

			JsonValidator.ValidateSchemaUtf8(json, schema.AsView(), JsonValidationOptions.None, ref context,
				out var result);
			context.Dispose();

			Assert.AreEqual(JsonOperationError.ScratchCapacityExceeded, result.ErrorCode);
			Assert.IsTrue(result.IsResourceError);
			Assert.AreEqual(2ul, result.ErrorMetadata, "Words needed");
		}

		/// <summary>Validates in both encodings with a <see cref="JsonValidationContext.ForSchema"/> context; they
		/// must agree.</summary>
		private static JsonOperationError Validate(string schemaText, string json)
		{
			using var schema = TestUtils.CompileSchema(schemaText);
			var view = schema.AsView();
			var context = JsonValidationContext.ForSchema(view, Depth, Allocator.Persistent);

			try
			{
				JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(json), view, JsonValidationOptions.None,
					ref context, out var utf8);
				JsonValidator.ValidateSchemaUtf16(json, view, JsonValidationOptions.None, ref context, out var utf16);

				Assert.AreEqual(utf8.ErrorCode, utf16.ErrorCode, "UTF-8 and UTF-16 disagree.");
				return utf8.ErrorCode;
			}
			finally
			{
				context.Dispose();
			}
		}

		/// <summary>An object schema with required <c>p0..</c> and then optional properties, all <c>#number</c>.</summary>
		private static string ObjectSchema(int required, int optional)
		{
			var properties = Enumerable.Range(0, required).Select(i => $"\"p{i}\": #number")
				.Concat(Enumerable.Range(required, optional).Select(i => $"#optional \"p{i}\": #number"));

			return "{ " + string.Join(", ", properties) + " }";
		}

		private static string ObjectJson(System.Collections.Generic.IEnumerable<int> keys)
		{
			return "{" + string.Join(", ", keys.Select(i => $"\"p{i}\": {i}")) + "}";
		}
	}
}
