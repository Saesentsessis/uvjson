using System;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>The root node of a compiled schema, the keys an object may declare, and string options.</summary>
	public class SchemaCompilerTests
	{
		private const string ImportFolder = "Assets/UvjsonSchemaCompilerTests";

		#region Root

		// The root is the last node. These roots match a node the referenced schemas already added, or are a reference
		[TestCase("[ #number ]", "[1]")]
		[TestCase("#number", "1")]
		[TestCase("#anchor(Own) #bool", "true")]
		[TestCase("{ \"x\": #number }", "{\"x\":1}")]
		[TestCase("#ref(First)", "[1]")]
		[TestCase("{ \"z\": #number }", "{\"z\":1}")]
		public void Root_AfterReferencedSchemas_IsTheSchemasOwn(string schemaText, string valid)
		{
			var context = new NativeJsonSchema.ImportContext(32, 256, Allocator.TempJob);

			try
			{
				Compile("#anchor(First) [ #number ]", ref context);
				Compile("{ \"x\": #number }", ref context);
				Compile("{ \"y\": #bool }", ref context);
				Compile(schemaText, ref context);

				Assert.AreEqual(JsonOperationError.None, context.OperationResult.Value.ErrorCode);

				using var schema = new NativeJsonSchema(context.Nodes.AsArray(), context.Properties.AsArray(),
					context.Keys.AsArray(), Allocator.Temp);

				Assert.AreEqual(JsonOperationError.None, Validate(in schema, valid));
				Assert.AreNotEqual(JsonOperationError.None, Validate(in schema, "{\"y\":true}"));
			}
			finally
			{
				context.Dispose();
			}
		}

		[TestCase("#anchor(A) #ref(A)")]
		[TestCase("{ \"a\": #anchor(A) #ref(A) }")]
		[TestCase("[ #anchor(A) #ref(A) ]")]
		[TestCase("{ \"a\": #anchor(A) #ref(B), \"b\": #anchor(B) #ref(A) }")]
		[TestCase("#ref(Missing)")]
		[TestCase("{ \"a\": #ref(Missing) }")]
		public void References_ThatReachNoNode_AreAnError(string schemaText)
		{
			Assert.AreEqual(JsonOperationError.FoundUnresolvedReference, CompileError(schemaText, out _));
		}

		[TestCase("{ \"a\": #ref(B), \"b\": #anchor(B) #number }")]
		[TestCase("{ \"a\": #anchor(A) #ref(B), \"b\": #anchor(B) #number }")]
		[TestCase("{ \"a\": #anchor(A) #ref(C), \"b\": #ref(A), #optional \"c\": #anchor(C) #number }")]
		public void References_ThroughOtherReferences_ReachTheNode(string schemaText)
		{
			using var schema = TestUtils.CompileSchema(schemaText);

			Assert.AreEqual(JsonOperationError.None, Validate(in schema, "{\"a\":1,\"b\":2}"));
			Assert.AreEqual(JsonOperationError.ValueIsNotANumber, Validate(in schema, "{\"a\":true,\"b\":2}"));
			Assert.AreEqual(JsonOperationError.ValueIsNotANumber, Validate(in schema, "{\"a\":1,\"b\":true}"));
		}

		[Test]
		public void Import_IdenticalReferencedSchemas_ResolveToTheirOwnNodes()
		{
			Directory.CreateDirectory(ImportFolder);

			try
			{
				const string point = "{ \"x\": #number, \"y\": #number }";

				Write("Position", point);
				Write("Flag", "{ \"on\": #bool }");
				Write("Size", point);
				Write("Main",
					"{ \"position\": #ref(Position), \"flag\": #ref(Flag), \"size\": #ref(Size) }");
				AssetDatabase.Refresh();

				AssignReferences("Main", "Position", "Flag", "Size");

				var main = AssetDatabase.LoadAssetAtPath<JsonSchemaDescriptor>(PathOf("Main"));

				Assert.IsNotNull(main);
				Assert.AreEqual(JsonOperationError.None, Validate(in main.RuntimeSchema,
					"{\"position\":{\"x\":1,\"y\":2},\"flag\":{\"on\":true},\"size\":{\"x\":3,\"y\":4}}"));
				Assert.AreNotEqual(JsonOperationError.None, Validate(in main.RuntimeSchema,
					"{\"position\":{\"x\":1,\"y\":2},\"flag\":{\"on\":true},\"size\":{\"on\":true}}"));

				// Deleting the file doesn't call OnDisable, which frees the asset's native schema
				Resources.UnloadAsset(main);
			}
			finally
			{
				AssetDatabase.DeleteAsset(ImportFolder);
			}
		}

		#endregion

		#region Keys

		[TestCase("{ \"a\": #number, \"a\": #number }", 16)]
		[TestCase("{ \"a\": #number, \"b\": #bool, \"a\": #bool }", 28)]
		[TestCase("{ \"a\": #number, #optional \"a\": #bool }", 26)]
		[TestCase("{ #optional \"a\": #bool, \"a\": #number }", 24)]
		[TestCase("{ #optional \"a\": #bool, #optional \"a\": #bool }", 34)]
		[TestCase("[ { \"o\": { \"a\": #number, \"a\": #number } } ]", 25)]
		public void Object_WithADuplicateKey_IsAnError(string schemaText, int keyIndex)
		{
			Assert.AreEqual(JsonOperationError.DuplicatePropertyDeclaration, CompileError(schemaText, out var index));
			Assert.AreEqual(keyIndex, index);
		}

		// Past 32 keys they're found another way
		[Test]
		public void WideObject_WithADuplicateKey_IsAnError([Values(31, 32, 33, 34, 100)] int count, [Values] bool isOptional)
		{
			var keys = Enumerable.Range(0, count).Select(i => (i % 3 == 0 ? "#optional " : "") + $"\"k{i}\": #number").ToArray();
			Assert.AreEqual(JsonOperationError.None, CompileError("{" + string.Join(",", keys) + "}", out _));

			foreach (var duplicate in new[] { 0, 1, count / 2, count - 1 })
			{
				var text = "{" + string.Join(",", keys) + (isOptional ? ",#optional " : ",");
				Assert.AreEqual(JsonOperationError.DuplicatePropertyDeclaration, CompileError(text + $"\"k{duplicate}\": #bool}}", out var index));
				Assert.AreEqual(text.Length, index);
			}
		}

		[Test]
		public void SameKey_InDifferentObjects_IsFine()
		{
			using var schema = TestUtils.CompileSchema("{ \"a\": { \"a\": #number }, \"b\": { \"a\": #bool } }");

			Assert.AreEqual(JsonOperationError.None, Validate(in schema, "{\"a\":{\"a\":1},\"b\":{\"a\":true}}"));
		}

		#endregion

		#region Strings

		[TestCase("#string", JsonOperationError.StringIsEmpty)]
		[TestCase("#string(empty: false)", JsonOperationError.StringIsEmpty)]
		[TestCase("#string(empty: true)", JsonOperationError.None)]
		public void EmptyString_FollowsTheEmptyOption(string schemaText, JsonOperationError expected)
		{
			using var schema = TestUtils.CompileSchema(schemaText);

			Assert.AreEqual(expected, Validate(in schema, "\"\""));
			Assert.AreEqual(JsonOperationError.None, Validate(in schema, "\"a\""));
		}

		[TestCase("#string(min: 3)", JsonStringOptions.MinLength, 3u, 0u)]
		[TestCase("#string(max: 32)", JsonStringOptions.MaxLength, 0u, 32u)]
		[TestCase("#string(min:3,max:32)", JsonStringOptions.InRange, 3u, 32u)]
		[TestCase("#string ( max: 32 , min: 3 )", JsonStringOptions.InRange, 3u, 32u)]
		[TestCase("#string(min: 7, max: 7)", JsonStringOptions.InRange, 7u, 7u)]
		[TestCase("#string(empty: true, max: 0)", JsonStringOptions.CanBeEmpty | JsonStringOptions.MaxLength, 0u, 0u)]
		[TestCase("#string(max: 5, empty: true)", JsonStringOptions.CanBeEmpty | JsonStringOptions.MaxLength, 0u, 5u)]
		[TestCase("#string(empty: false, min: 1)", JsonStringOptions.MinLength, 1u, 0u)]
		[TestCase("#string(max: 2147483647)", JsonStringOptions.MaxLength, 0u, 2147483647u)]
		public void StringLimits_AreCompiled(string schemaText, JsonStringOptions options, uint min, uint max)
		{
			using var schema = TestUtils.CompileSchema(schemaText);
			var node = schema.Nodes[schema.Nodes.Length - 1];

			Assert.AreEqual(JsonSchemaType.String, node.Type);
			Assert.AreEqual(options, node.StringOptions);
			Assert.AreEqual(min, node.MinLength);
			Assert.AreEqual(max, node.MaxLength);
		}

		// The error is at the declaration's opening bracket
		[TestCase("#string(empty: true, min: 3)")]
		[TestCase("#string(min: 3, empty: true)")]
		[TestCase("#string(empty: true, min: 0)")]
		[TestCase("#string(min: 0)")]
		[TestCase("#string(max: 0)")]
		[TestCase("#string(empty: false, max: 0)")]
		[TestCase("#string(min: 5, max: 4)")]
		public void StringLimits_ThatContradict_AreAnError(string schemaText)
		{
			Assert.AreEqual(JsonOperationError.ConflictingStringLimits, CompileError(schemaText, out var index));
			Assert.AreEqual(7, index);
		}

		[TestCase("#string(min: -1)", JsonOperationError.InvalidStringDeclaration)]
		[TestCase("#string(min: )", JsonOperationError.InvalidStringDeclaration)]
		[TestCase("#string(max: x)", JsonOperationError.InvalidStringDeclaration)]
		[TestCase("#string(max: 1.5)", JsonOperationError.InvalidStringDeclaration)]
		[TestCase("#string(max: 2147483648)", JsonOperationError.InvalidStringDeclaration)]
		[TestCase("#string(max: 99999999999999999999999)", JsonOperationError.InvalidStringDeclaration)]
		[TestCase("#string(min: 1, min: 2)", JsonOperationError.InvalidStringDeclaration)]
		[TestCase("#string(empty: false, empty: true)", JsonOperationError.InvalidStringDeclaration)]
		[TestCase("#string(empty: maybe)", JsonOperationError.InvalidStringDeclaration)]
		[TestCase("#string(length: 3)", JsonOperationError.InvalidStringDeclaration)]
		[TestCase("#string(", JsonOperationError.UnexpectedEndWhileParsingDeclaration)]
		[TestCase("#string(min: 1", JsonOperationError.UnexpectedEndWhileParsingDeclaration)]
		[TestCase("#string(min: 1,", JsonOperationError.UnexpectedEndWhileParsingDeclaration)]
		public void StringLimits_ThatAreMalformed_AreAnError(string schemaText, JsonOperationError expected)
		{
			Assert.AreEqual(expected, CompileError(schemaText, out _));
		}

		[Test]
		public void StringNodes_AreSharedOnlyWithEqualLimits()
		{
			using var schema = TestUtils.CompileSchema(
				"{ \"a\": #string(max: 5), \"b\": #string(max: 5), \"c\": #string(max: 6), \"d\": #string }");

			// Three string nodes and the object
			Assert.AreEqual(4, schema.Nodes.Length);
		}

		[TestCase("#string(min: 3, max: 32)", "(empty: false, min: 3, max: 32)")]
		[TestCase("#string(empty: true, max: 4)", "(empty: true, max: 4)")]
		[TestCase("#string", "(empty: false)")]
		public void SchemaToString_ShowsStringLimits(string schemaText, string expected)
		{
			using var schema = TestUtils.CompileSchema(schemaText);

			StringAssert.Contains(expected, JsonUtils.SchemaToString(in schema, null, null));
		}

		#endregion

		#region The whole text

		[TestCase("[ #number ] ]", 12)]
		[TestCase("#number #bool", 8)]
		[TestCase("#boolean", 5)]
		[TestCase("#string(min: 1) x", 16)]
		[TestCase("#ref(A)) #anchor(A) #number", 7)]
		public void TextAfterTheRoot_IsAnError(string schemaText, int index)
		{
			Assert.AreEqual(JsonOperationError.TrailingGarbage, CompileError(schemaText, out var actual));
			Assert.AreEqual(index, actual);
		}

		// They nest without brackets. 100,000 of them used to crash the Editor
		[TestCase(128, true)]
		[TestCase(129, false)]
		[TestCase(100000, false)]
		public void AnchorsAroundEachOther_HaveALimit(int count, bool isValid)
		{
			foreach (var between in new[] { " ", " #nullable " })
			{
				var text = string.Concat(Enumerable.Range(0, count).Select(i => $"#anchor(a{i}){between}")) + "#bool";

				if (isValid)
					TestUtils.CompileSchema(text).Dispose();
				else
					StringAssert.Contains("limit of 128", Assert.Throws<InvalidDataException>(() => TestUtils.CompileSchema(text).Dispose()).Message);
			}

			// One after another they don't count
			TestUtils.CompileSchema("{ " + string.Join(", ", Enumerable.Range(0, 300).Select(i => $"\"k{i}\": #anchor(a{i}) #bool")) + " }").Dispose();
		}

		[TestCase("")]
		[TestCase(" \n ")]
		[TestCase("#anchor(A)")]
		[TestCase("#anchor(A")]
		[TestCase("#anchor(A #number")]
		[TestCase("{ \"a\": #anchor(A) #number, \"b\": #ref(A")]
		public void UnfinishedText_IsAnError(string schemaText)
		{
			Assert.AreNotEqual(JsonOperationError.None, CompileError(schemaText, out _));
		}

		[TestCase("#flexible{}")]
		[TestCase("#flexible {}")]
		[TestCase("[#flexible{}]")]
		[TestCase("#any")]
		[TestCase("#bool")]
		[TestCase("#string")]
		[TestCase("[#bool]")]
		[TestCase("[#any]")]
		[TestCase("#nullable#bool")]
		[TestCase("#nullable[#nullable{}]")]
		public void ShortestDeclarations_Compile(string schemaText)
		{
			Assert.AreEqual(JsonOperationError.None, CompileError(schemaText, out _));
		}

		#endregion

		#region Number limits

		[TestCase("#number(min: 5, max: 4)", JsonOperationError.InvalidNumberDeclaration)]
		[TestCase("#number(max: -5, min: -4)", JsonOperationError.InvalidNumberDeclaration)]
		[TestCase("#number(min: 1, min: 2)", JsonOperationError.InvalidNumberDeclaration)]
		[TestCase("#number(max: 1, max: 2)", JsonOperationError.InvalidNumberDeclaration)]
		[TestCase("#number(, min: 1)", JsonOperationError.InvalidNumberDeclaration)]
		[TestCase("#number(min: 1.5)", JsonOperationError.InvalidNumberDeclaration)]
		[TestCase("#number(min: x)", JsonOperationError.InvalidNumberDeclaration)]
		[TestCase("#number(min: 9223372036854775808)", JsonOperationError.InvalidNumberDeclaration)]
		[TestCase("#number(max: 9223372036854775808)", JsonOperationError.InvalidNumberDeclaration)]
		[TestCase("#number(min: -1, max: 9223372036854775808)", JsonOperationError.InvalidNumberDeclaration)]
		[TestCase("#number(max: 9223372036854775808, min: -1)", JsonOperationError.InvalidNumberDeclaration)]
		[TestCase("#number(min: 9223372036854775808, max: 5)", JsonOperationError.InvalidNumberDeclaration)]
		[TestCase("#number(min: 9223372036854775809, max: 9223372036854775808)", JsonOperationError.InvalidNumberDeclaration)]
		[TestCase("#number(min: 0, max: 18446744073709551616)", JsonOperationError.InvalidNumberDeclaration)]
		[TestCase("#number(min: 0, max: 184467440737095516150)", JsonOperationError.InvalidNumberDeclaration)]
		[TestCase("#number(min: -9223372036854775809, max: 5)", JsonOperationError.InvalidNumberDeclaration)]
		[TestCase("#number(min: 0, max: 9223372036854775808", JsonOperationError.InvalidNumberDeclaration)]
		[TestCase("#number(min: 1", JsonOperationError.InvalidNumberDeclaration)]
		[TestCase("#decimal(min: 5, max: 4.5)", JsonOperationError.InvalidDecimalDeclaration)]
		[TestCase("#decimal(min: 1, min: 2)", JsonOperationError.InvalidDecimalDeclaration)]
		[TestCase("#decimal(max: 1, max: 2)", JsonOperationError.InvalidDecimalDeclaration)]
		public void NumberLimits_ThatMakeNoSense_AreAnError(string schemaText, JsonOperationError expected)
		{
			Assert.AreEqual(expected, CompileError(schemaText, out _));
		}

		[TestCase("#number(min: 5, max: 5)", "5", "6")]
		[TestCase("#number(max:-1,min:-3)", "-2", "0")]
		[TestCase("#number(min: -9223372036854775808, max: 9223372036854775807)", "-9223372036854775808", "1.5")]
		[TestCase("#number(min: 0, max: 18446744073709551615)", "18446744073709551615", "-1")]
		[TestCase("#number( max:9223372036854775808,min:3 )", "9223372036854775808", "9223372036854775809")]
		[TestCase("#number(min: 18446744073709551615, max: 18446744073709551615)", "18446744073709551615", "18446744073709551614")]
		[TestCase("#decimal(min: 0.5, max: 0.5)", "0.5", "0.6")]
		public void NumberLimits_AreCompiled(string schemaText, string valid, string invalid)
		{
			using var schema = TestUtils.CompileSchema(schemaText);

			Assert.AreEqual(JsonOperationError.None, Validate(in schema, valid));
			Assert.AreNotEqual(JsonOperationError.None, Validate(in schema, invalid));
		}

		// One number with a limit beyond a long says nothing about the next one
		[Test]
		public void UnsignedLimits_StayWithTheirNumber()
		{
			using var schema = TestUtils.CompileSchema(
				"{ \"a\": #number(min: 0, max: 18446744073709551615), \"b\": #number(min: 0, max: 5), \"c\": #number(max: -1), \"d\": #number }");
			var numbers = schema.Nodes.ToArray().Where(node => node.Type == JsonSchemaType.Number).ToArray();

			CollectionAssert.AreEquivalent(new[] { true, false, false, false }, numbers.Select(node => node.IsUnsigned));
			Assert.IsTrue(numbers.All(node => node.IsWholeNumber));

			var unsigned = numbers.Single(node => node.IsUnsigned);
			Assert.AreEqual(ulong.MinValue, unsigned.MinULong);
			Assert.AreEqual(ulong.MaxValue, unsigned.MaxULong);
			Assert.AreEqual(JsonNumberOptions.WholeNumber | JsonNumberOptions.InRange, unsigned.NumberOptions);
			Assert.AreEqual(JsonOperationError.None, Validate(schema, "{\"a\":18446744073709551615,\"b\":5,\"c\":-9,\"d\":-9}"));
			Assert.AreEqual(JsonOperationError.WholeNumberIsTooLarge, Validate(schema, "{\"a\":1,\"b\":6,\"c\":-9,\"d\":-9}"));
		}

		#endregion

		#region Decimal limits

		[TestCase("#decimal(max: 1e999)")]
		[TestCase("#decimal(min: -1e999)")]
		[TestCase("#decimal(max: 1e1000)")]
		[TestCase("#decimal(min: 1.7976931348623159e308)")]
		public void DecimalLimits_TooLargeForADouble_AreAnError(string schemaText)
		{
			Assert.AreEqual(JsonOperationError.DecimalNumberIsOutOfBounds, CompileError(schemaText, out _));
		}

		[TestCase("#decimal(min: 1e-1000, max: 1e0001)", "10", JsonOperationError.None)]
		[TestCase("#decimal(min: 1e-1000, max: 1e0001)", "0", JsonOperationError.None)]
		[TestCase("#decimal(min: 1e-1000, max: 1e0001)", "11", JsonOperationError.DecimalNumberIsTooLarge)]
		[TestCase("#decimal(min: -1.7976931348623157e308)", "-1.7976931348623157e308", JsonOperationError.None)]
		[TestCase("#decimal(min: -2.50, max: -0.5)", "-0.4", JsonOperationError.DecimalNumberIsTooLarge)]
		public void DecimalLimits_ThatFitADouble_AreKept(string schemaText, string json, JsonOperationError expected)
		{
			using var schema = TestUtils.CompileSchema(schemaText);
			Assert.AreEqual(expected, Validate(schema, json));
		}

		[TestCase("#decimal(min: -)")]
		[TestCase("#decimal(min: -")]
		[TestCase("#decimal(max: x)")]
		public void DecimalLimits_ThatAreMalformed_AreAnError(string schemaText)
		{
			Assert.AreNotEqual(JsonOperationError.None, CompileError(schemaText, out _));
		}

		#endregion

		#region Damaged text

		private static readonly string[] Texts =
		{
			"{ \"a\": #anchor(A) { \"b\": #number(min: -5, max: 123456789012) }, #optional \"c\": #ref(A), \"d\": [ #ref(A) ] }",
			"#flexible { \"s\": #string(empty: true, max: 40), \"t\": #string(min: 3), #optional \"\\u0069\\n\": #bool }",
			"[ #decimal(min: -1.5e+10, max: 123456789.125) ]", "#string(empty: false)", "[ [ #any ] ]", "#decimal", "#number",
			"{ \"n\": #nullable #ref(N), \"m\": #anchor(N) [ #any ], #optional \"u\": #nullable #unique [ #nullable #bool ] }"
		};

		// Neither the compiler nor the scans read past the text, wherever it ends
		[Test]
		public unsafe void CutText_IsReadWithinItsBounds()
		{
			using var memory = new GuardedMemory(4096);

			foreach (var text in Texts)
			{
				var bytes = Encoding.UTF8.GetBytes(text);

				for (var length = 0; length <= bytes.Length; length++)
				{
					var data = memory.PlaceAtEnd(bytes.AsSpan(0, length));
					var error = CompileAndScan(data, length);

					if (length == bytes.Length)
						Assert.AreEqual(JsonOperationError.None, error, text);
					else if (text[0] is '{' or '[')
						Assert.AreNotEqual(JsonOperationError.None, error, text[..length]);
				}
			}
		}

		// Whatever the text, the compiler returns, and what it accepts is a schema that can be used
		[Test]
		public unsafe void RandomlyDamagedText_CompilesOrFails()
		{
			const string alphabet = "{}[]()#\":,\\ \n0123456789-.eaminxrefanchor";

			using var memory = new GuardedMemory(4096);
			var random = new System.Random(20261224);
			var compiled = 0;

			for (var i = 0; i < 6000; i++)
			{
				var bytes = Encoding.UTF8.GetBytes(Texts[random.Next(Texts.Length)]).ToList();

				for (var edits = random.Next(1, 4); edits > 0; edits--)
				{
					var at = random.Next(bytes.Count);

					switch (random.Next(3))
					{
						case 0: bytes[at] = (byte)alphabet[random.Next(alphabet.Length)]; break;
						case 1: bytes.Insert(at, (byte)alphabet[random.Next(alphabet.Length)]); break;
						default: bytes.RemoveRange(at, Math.Min(random.Next(1, 6), bytes.Count - at - (at == 0 ? 1 : 0))); break;
					}
				}

				if (CompileAndScan(memory.PlaceAtEnd(bytes.ToArray()), bytes.Count) == JsonOperationError.None)
					compiled++;
			}

			Assert.Greater(compiled, 100);
			Assert.Less(compiled, 5000);
		}

		private static unsafe JsonOperationError CompileAndScan(byte* data, int length)
		{
			var context = new NativeJsonSchema.ImportContext(32, 256, Allocator.TempJob);
			var ranges = new UnsafeList<RangeInt>(1, Allocator.Temp);

			try
			{
				var text = new ReadOnlySpan<byte>(data, length);
				JsonUtils.ExtractTags(text, ref ranges, ref ranges);
				JsonUtils.ExtractProperties(text, ref ranges);

				foreach (var range in ranges)
					Assert.IsTrue(range.start >= 0 && range.length >= 0 && range.end <= length);

				var array = NativeArrayUnsafeUtility.ConvertExistingDataToNativeArray<byte>(data, length, Allocator.None);
				NativeJsonSchema.Traverse(array, ref context);

				var error = context.OperationResult.Value.ErrorCode;

				if (error != JsonOperationError.None)
					return error;

				using var schema = new NativeJsonSchema(context.Nodes.AsArray(), context.Properties.AsArray(),
					context.Keys.AsArray(), Allocator.Temp);

				foreach (var property in schema.Properties)
					Assert.IsTrue((uint)property.NodeIndex < (uint)schema.Nodes.Length);

				foreach (var node in schema.Nodes)
					Assert.IsTrue(node.Type != JsonSchemaType.Array || (uint)node.ArrayElementSchemaIndex < (uint)schema.Nodes.Length);

				Validate(in schema, "{\"a\":[1,\"x\",null,{\"b\":true}]}");
				return error;
			}
			finally
			{
				ranges.Dispose();
				context.Dispose();
			}
		}

		#endregion

		// What the Inspector shows is the schema's source again, with other names and spacing
		[TestCase("[ #number(min: -5, max: 7) ]")]
		[TestCase("[ #number(min: 9223372036854775808, max: 18446744073709551615) ]")]
		[TestCase("{ \"a\": #string(empty: true, max: 4), \"c\": #string(min: 2), #optional \"b \\\" \\n\": #decimal(min: 0.5) }")]
		[TestCase("#flexible { \"a\": #anchor(A) { \"x\": #bool }, \"b\": [ #ref(A) ], \"c\": #ref(A) }")]
		[TestCase("#anchor(Tree) { \"value\": #bool, #optional \"left\": #ref(Tree), #optional \"right\": #ref(Tree) }")]
		public void SchemaToString_CompilesToTheSameSchema(string schemaText)
		{
			using var schema = TestUtils.CompileSchema(schemaText);
			var printed = System.Text.RegularExpressions.Regex.Replace(JsonUtils.SchemaToString(in schema, null, null), "<[^>]*>", "");
			using var again = TestUtils.CompileSchema(printed);

			Assert.AreEqual(printed, System.Text.RegularExpressions.Regex.Replace(JsonUtils.SchemaToString(in again, null, null), "<[^>]*>", ""));
			CollectionAssert.AreEqual(schema.Nodes.ToArray().Select(node => node.Type), again.Nodes.ToArray().Select(node => node.Type));
			CollectionAssert.AreEqual(schema.Keys.ToArray(), again.Keys.ToArray());
		}

		internal static JsonOperationError CompileError(string schemaText, out int index)
		{
			var context = new NativeJsonSchema.ImportContext(32, 256, Allocator.TempJob);

			try
			{
				Compile(schemaText, ref context);

				var result = context.OperationResult.Value;
				index = result.CharacterIndex;

				return result.ErrorCode;
			}
			finally
			{
				context.Dispose();
			}
		}

		// As the importer does it: every schema of one import goes through the same context
		private static void Compile(string schemaText, ref NativeJsonSchema.ImportContext context)
		{
			var bytes = Encoding.UTF8.GetBytes(schemaText);

			using var buffer = new NativeArray<byte>(bytes.Length + 8, Allocator.TempJob);
			NativeArray<byte>.Copy(bytes, buffer, bytes.Length);

			NativeJsonSchema.Traverse(buffer.GetSubArray(0, bytes.Length), ref context);
		}

		private static JsonOperationError Validate(in NativeJsonSchema schema, string json)
		{
			var view = schema.AsView();
			var context = JsonValidationContext.ForSchema(view, JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);

			JsonValidator.ValidateSchemaUtf8(Encoding.UTF8.GetBytes(json), view, JsonValidationOptions.None, ref context,
				out var result);
			context.Dispose();

			return result.ErrorCode;
		}

		private static string PathOf(string name) => $"{ImportFolder}/{name}.uvjsonschema";

		private static void Write(string name, string schemaText) => File.WriteAllText(PathOf(name), schemaText);

		private static void AssignReferences(string name, params string[] aliases)
		{
			var importer = AssetImporter.GetAtPath(PathOf(name));

			using var serialized = new SerializedObject(importer);
			var references = serialized.FindProperty("references");
			references.arraySize = aliases.Length;

			for (var i = 0; i < aliases.Length; i++)
			{
				var element = references.GetArrayElementAtIndex(i);
				element.FindPropertyRelative("alias").stringValue = aliases[i];
				element.FindPropertyRelative("target").objectReferenceValue =
					AssetDatabase.LoadAssetAtPath<JsonSchemaDescriptor>(PathOf(aliases[i]));
			}

			serialized.ApplyModifiedPropertiesWithoutUndo();
			importer.SaveAndReimport();
		}
	}
}
