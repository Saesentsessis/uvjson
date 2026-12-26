using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// <c>#nullable</c> and <c>#any</c> in the schema compiler: errors, references, and printing. What they accept is in
	/// <see cref="SchemaValidationTwinTests"/>, <see cref="UniqueElementTests"/> and the random schemas.
	/// </summary>
	public class NullableAndAnyTests
	{
		[TestCase("#null", JsonOperationError.InvalidNullableDeclaration, 0)]
		[TestCase("{ 'a': #null }", JsonOperationError.InvalidNullableDeclaration, 7)]
		[TestCase("#nullable #any", JsonOperationError.InvalidNullableDeclaration, 10)]
		[TestCase("#nullable #nullable #bool", JsonOperationError.InvalidNullableDeclaration, 10)]
		[TestCase("#nullable #null", JsonOperationError.InvalidNullableDeclaration, 10)]
		[TestCase("#nullable", JsonOperationError.UnexpectedEndWhileParsingValue, 9)]
		[TestCase("[ #nullable ]", JsonOperationError.InvalidDeclaration, 12)]
		[TestCase("{ #nullable 'a': #bool }", JsonOperationError.InvalidOptionalDeclaration, 3)]
		[TestCase("#an", JsonOperationError.UnexpectedEndWhileParsingDeclaration, 1)]
		[TestCase("#anything", JsonOperationError.TrailingGarbage, 4)]
		// The name of the missing or endless reference, also behind a nullable one
		[TestCase("[ #nullable #ref(Missing) ]", JsonOperationError.FoundUnresolvedReference, 17)]
		[TestCase("[ #anchor(A) #nullable #ref(A) ]", JsonOperationError.FoundUnresolvedReference, -1)]
		[TestCase("{ 'a': #anchor(A) #nullable #ref(B), 'b': #anchor(B) #nullable #ref(A) }", JsonOperationError.FoundUnresolvedReference, 33)]
		public void Schema_IsAnError(string schemaText, JsonOperationError code, int index)
		{
			Assert.AreEqual(code, SchemaCompilerTests.CompileError(Raw(schemaText), out var actual));

			if (index >= 0)
				Assert.AreEqual(index, actual);
		}

		// Only the reference that says so accepts null, not what it refers to
		[TestCase("{ 'a': #nullable #ref(B), 'b': #anchor(B) #number }")]
		[TestCase("{ 'b': #anchor(B) #number, 'a': #nullable #ref(B) }")]
		[TestCase("{ 'a': #nullable #anchor(B) #number, 'b': #ref(B) }")]
		[TestCase("{ 'b': #ref(B), 'a': #nullable #anchor(B) #number }")]
		[TestCase("{ 'a': #ref(C), #optional 'c': #anchor(C) #nullable #ref(B), 'b': #anchor(B) #number }")]
		[TestCase("{ 'a': #nullable #ref(C), #optional 'c': #anchor(C) #nullable #ref(B), 'b': #anchor(B) #number }")]
		[TestCase("{ 'a': #nullable #ref(C), 'b': #ref(C), #optional 'c': #anchor(C) #ref(D), #optional 'd': #anchor(D) #number }")]
		public void Reference_CanBeNullable(string schemaText)
		{
			AssertVerdict(schemaText, "{'a':1,'b':2}", JsonOperationError.None);
			AssertVerdict(schemaText, "{'a':null,'b':2}", JsonOperationError.None);
			AssertVerdict(schemaText, "{'a':1,'b':null}", JsonOperationError.ValueIsNotANumber);
			AssertVerdict(schemaText, "{'a':true,'b':2}", JsonOperationError.ValueIsNotANumber);
		}

		[TestCase("{ 'v': #number, 'next': #nullable #ref(Node) }", "#anchor(Node) ")]
		[TestCase("{ 'v': #number, 'next': #ref(Node) }", "#anchor(Node) #nullable ")]
		public void Recursion_CanEndWithNull(string node, string start)
		{
			AssertVerdict(start + node, "{'v':1,'next':{'v':2,'next':{'v':3,'next':null}}}", JsonOperationError.None);
			AssertVerdict(start + node, "{'v':1,'next':{'v':null,'next':null}}", JsonOperationError.ValueIsNotANumber);
			AssertVerdict(start + node, "{'v':1,'next':{'v':2}}", JsonOperationError.MissingRequiredFields);
			AssertVerdict(start + node, "null", start.Contains("nullable") ? JsonOperationError.None : JsonOperationError.ValueIsNotAnObject);
		}

		// A copy of a #unique array compares the same key, whether the array or the copy comes first
		[TestCase("{ 'a': #nullable #ref(L), 'b': #anchor(L) #unique(id) [ { 'x': #bool, 'id': #number } ] }")]
		[TestCase("{ 'b': #anchor(L) #unique(id) [ { 'x': #bool, 'id': #number } ], 'a': #nullable #ref(L) }")]
		[TestCase("{ 'b': #anchor(L) #unique(id) [ #ref(I) ], 'a': #nullable #ref(L), #optional 'i': #anchor(I) { 'x': #bool, 'id': #number } }")]
		public void NullableCopyOfAUniqueArray_ComparesTheKey(string schemaText)
		{
			const string fine = "[{'x':true,'id':1},{'x':true,'id':2}]";
			const string twice = "[{'x':true,'id':1},{'x':false,'id':1}]";

			AssertVerdict(schemaText, $"{{'a':{fine},'b':{fine}}}", JsonOperationError.None);
			AssertVerdict(schemaText, $"{{'a':null,'b':{fine}}}", JsonOperationError.None);
			AssertVerdict(schemaText, $"{{'a':{twice},'b':{fine}}}", JsonOperationError.DuplicateArrayElement);
			AssertVerdict(schemaText, $"{{'a':{fine},'b':{twice}}}", JsonOperationError.DuplicateArrayElement);
			AssertVerdict(schemaText, $"{{'a':{fine},'b':null}}", JsonOperationError.ValueIsNotAnArray);
		}

		// Null is one of its values already, so this changes nothing
		[TestCase("{ 'a': #nullable #ref(X), 'x': #anchor(X) #any }")]
		[TestCase("{ 'x': #anchor(X) #any, 'a': #nullable #ref(X) }")]
		public void NullableReferenceToAny_IsAny(string schemaText)
		{
			AssertVerdict(schemaText, "{'a':null,'x':null}", JsonOperationError.None);
			AssertVerdict(schemaText, "{'a':[1,'b'],'x':{}}", JsonOperationError.None);
		}

		[TestCase("{ 'a': #nullable #string, 'b': #nullable #string, 'c': #string }", 3)]
		[TestCase("{ 'a': #nullable { 'x': #bool }, 'b': #nullable { 'x': #bool }, 'c': { 'x': #bool } }", 4)]
		[TestCase("{ 'a': [ #any ], 'b': [ #any ], 'c': #any }", 3)]
		public void EqualNodes_AreShared(string schemaText, int nodeCount)
		{
			using var schema = TestUtils.CompileSchema(Raw(schemaText));
			Assert.AreEqual(nodeCount, schema.Nodes.Length);
		}

		// As the importer does it: the files share their nodes
		[Test]
		public void ReferenceToAnotherFile_CanBeNullable()
		{
			var context = new NativeJsonSchema.ImportContext(32, 256, Allocator.TempJob);

			try
			{
				foreach (var text in new[] { "#anchor(List) #unique(id) [ { 'n': #bool, 'id': #number } ]", "{ 'a': #nullable #ref(List), 'b': #ref(List) }" })
				{
					using var data = new NativeArray<byte>(Encoding.UTF8.GetBytes(Raw(text)), Allocator.TempJob);
					NativeJsonSchema.Traverse(data, ref context);
					Assert.AreEqual(JsonOperationError.None, context.OperationResult.Value.ErrorCode);
				}

				using var schema = new NativeJsonSchema(context.Nodes.AsArray(), context.Properties.AsArray(),
					context.Keys.AsArray(), Allocator.Temp);

				Assert.AreEqual(JsonOperationError.None, Validate(schema, "{'a':null,'b':[]}"));
				Assert.AreEqual(JsonOperationError.ValueIsNotAnArray, Validate(schema, "{'a':null,'b':null}"));
				Assert.AreEqual(JsonOperationError.DuplicateArrayElement, Validate(schema, "{'a':[{'n':true,'id':1},{'n':true,'id':1}],'b':[]}"));
			}
			finally
			{
				context.Dispose();
			}
		}

		[TestCase("[ #any ]")]
		[TestCase("#nullable #flexible { 'a': #nullable #string(empty: true, max: 5), #optional 'b': #nullable [ #nullable #decimal ] }")]
		[TestCase("{ 'a': #nullable #unique [ #nullable #number ], 'b': #nullable { 'c': #any } }")]
		[TestCase("{ 'a': #nullable #ref(P), 'b': #ref(P), 'c': #nullable #ref(P), #optional 'p': #anchor(P) { 'x': #number } }")]
		// The object and its nullable copy have the same properties, which lead back to the copy
		[TestCase("#anchor(Node) { 'v': #bool, 'next': #nullable #ref(Node) }")]
		[TestCase("#anchor(Node) #nullable { 'v': #bool, 'next': #ref(Node) }")]
		[TestCase("#anchor(List) [ #nullable #ref(List) ]")]
		public void SchemaToString_CompilesToTheSameSchema(string schemaText)
		{
			using var schema = TestUtils.CompileSchema(Raw(schemaText));
			var printed = Print(schema);
			using var again = TestUtils.CompileSchema(printed);

			Assert.AreEqual(Unnamed(printed), Unnamed(Print(again)));
			Assert.AreEqual(Regex.Matches(schemaText, "#any").Count > 0, printed.Contains("#any"));
			StringAssert.Contains(schemaText.Contains("#nullable") ? "#nullable" : "[", printed);

		}

		// Duplicate keys are looked for inside #any, which takes memory
		// Declared keys with any value are on the validators' way for undeclared ones, but aren't undeclared. Short: single-pass
		[TestCase(0)]
		[TestCase(200)]
		public void DeclaredKeyWithAnyValue_IsNotAnUndeclaredKey(int padding)
		{
			var keys = Enumerable.Range(0, 6).Select(i => $"k{i}").ToArray();
			var schema = Raw("#flexible { 'n': #number, " + string.Join(", ", keys.Select(key => $"'{key}': #any")) + " }");
			var declared = "'n':1," + string.Join(",", keys.Select((key, i) => i % 2 == 0 ? $"'{key}' : [{i}]" : $"'{key}':null"));
			var end = new string(' ', padding);

			// Room for the object and two undeclared keys
			Assert.AreEqual(JsonOperationError.None, Validate("{" + declared + ",'x':1,'y':2}"));
			Assert.AreEqual(JsonOperationError.None, Validate("{'x':1," + declared + ",'y':2}"));
			Assert.AreEqual(JsonOperationError.DuplicateObjectKey, Validate("{'x':1," + declared + ",'x':2}"));
			Assert.AreEqual(JsonOperationError.DuplicateObjectKey, Validate("{" + declared + ",'k3':2}"));
			Assert.AreEqual(JsonOperationError.MissingRequiredFields, Validate("{" + declared.Replace(",'k5':null", "") + ",'x':1}"));

			JsonOperationError Validate(string json)
			{
				using var native = TestUtils.CompileSchema(schema);
				var view = native.AsView();
				var context = new JsonValidationContext(8, 0, 3, Allocator.Persistent);

				try
				{
					JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(Raw(json) + end), view, JsonValidationOptions.None, ref context, out var utf8);
					JsonValidator.ValidateSchemaUtf16(Raw(json) + end, view, JsonValidationOptions.None, ref context, out var utf16);
					Assert.AreEqual(utf8.ErrorCode, utf16.ErrorCode);
					return utf8.ErrorCode;
				}
				finally
				{
					context.Dispose();
				}
			}
		}

		[Test]
		public void IndexesOfAnyNodes_AreRealOnes()
		{
			using var schema = TestUtils.CompileSchema(Raw("{ 'a': #any, 'b': [ #any ], 'c': #number }"));
			var root = schema.Nodes[schema.Nodes.Length - 1];
			var array = schema.Nodes[schema.Properties[root.PropertiesStartIndex + 1].NodeIndex];

			Assert.AreEqual(JsonSchemaType.Any, schema.Nodes[schema.Properties[root.PropertiesStartIndex].NodeIndex].Type);
			Assert.AreEqual(JsonSchemaType.Any, schema.Nodes[array.ArrayElementSchemaIndex].Type);
			Assert.AreEqual(JsonSchemaType.Number, schema.Nodes[schema.Properties[root.PropertiesStartIndex + 2].NodeIndex].Type);
		}

		[TestCase("[ #any ]", true)]
		[TestCase("{ 'a': #any }", true)]
		[TestCase("[ #nullable #string ]", false)]
		[TestCase("[ #unique [ #nullable #string ] ]", true)]
		public void ContextForSchema_HasRoomForKeys(string schemaText, bool needsSet)
		{
			using var schema = TestUtils.CompileSchema(Raw(schemaText));
			var context = JsonValidationContext.ForSchema(schema.AsView(), 8, Allocator.Persistent);
			var capacity = context.SeenCapacity;
			context.Dispose();

			Assert.AreEqual(needsSet, capacity > 0);
		}

		private static string Raw(string text) => text.Replace('\'', '"');

		private static string Print(in NativeJsonSchema schema) => Plain(JsonUtils.SchemaToString(in schema, null, null));

		private static string Plain(string richText) => Regex.Replace(richText, "<[^>]*>", "");

		// Anchors are numbered by their node
		private static string Unnamed(string printed)
		{
			var names = Regex.Matches(printed, @"Anchor_\d+").Select(match => match.Value).Distinct().ToList();
			return Regex.Replace(printed, @"Anchor_\d+", match => "Anchor" + (char)('A' + names.IndexOf(match.Value)));
		}

		private static void AssertVerdict(string schemaText, string json, JsonOperationError expected)
		{
			using var schema = TestUtils.CompileSchema(Raw(schemaText));
			Assert.AreEqual(expected, Validate(schema, json), json);
		}

		// Both validators: the spaces make it long enough for the two-stage one
		private static JsonOperationError Validate(in NativeJsonSchema schema, string json)
		{
			var context = JsonValidationContext.ForSchema(schema.AsView(), 16, Allocator.Persistent);
			JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(Raw(json)), schema.AsView(), JsonValidationOptions.None, ref context, out var shortResult);
			JsonValidator.ValidateSchemaUtf16(Raw(json) + new string(' ', 200), schema.AsView(), JsonValidationOptions.None, ref context, out var longResult);
			context.Dispose();

			Assert.AreEqual(shortResult.ErrorCode, longResult.ErrorCode, json);
			return shortResult.ErrorCode;
		}
	}
}
