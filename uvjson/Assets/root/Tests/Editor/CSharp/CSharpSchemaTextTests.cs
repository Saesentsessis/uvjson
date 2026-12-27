using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Saesentsessis.Editor.Json.Schema.CSharp;
using UnityEngine;

namespace Saesentsessis.Tests.Editor.Json.Schema.CSharp
{
	/// <summary>The text of the schemas made from C# types, and the errors of those that can't have one.</summary>
	public class CSharpSchemaTextTests
	{
		private const string AnyFloat = "#decimal(min: -3.4028235677973E+38, max: 3.4028235677973E+38)";
		private const string AnyInt = "#number(min: -2147483648, max: 2147483647)";

		[Test]
		public void Example_IsWrittenAsInTheDocumentation()
		{
			Assert.AreEqual(
				"#flexible {\n" +
				$"\t\"version\": {AnyInt},\n" +
				"\t\"discountPercent\": #number(min: 0, max: 100),\n" +
				"\t\"currency\": #string(min: 1),\n" +
				"\t#optional \"banner\": #nullable #string(empty: true),\n" +
				"\t\"items\": [ #flexible {\n" +
				"\t\t\"id\": #string(empty: true),\n" +
				$"\t\t\"price\": {AnyFloat}\n" +
				"\t} ]\n" +
				"}\n", TextOf(typeof(TestTypes.ShopConfig)));
		}

		[Test]
		public void Numbers_HaveTheLimitsOfTheirType()
		{
			AssertFields(typeof(TestTypes.Numbers),
				("i8", "#number(min: -128, max: 127)"),
				("u8", "#number(min: 0, max: 255)"),
				("i16", "#number(min: -32768, max: 32767)"),
				("u16", "#number(min: 0, max: 65535)"),
				("i32", AnyInt),
				("u32", "#number(min: 0, max: 4294967295)"),
				("i64", "#number"),
				("u64", "#number(min: 0, max: 18446744073709551615)"),
				("character", "#number(min: 0, max: 65535)"),
				("single", AnyFloat),
				("real", "#decimal"),
				("flag", "#bool"),
				("text", "#string(empty: true)"),
				("rarity", AnyInt),
				("byteEnum", "#number(min: 0, max: 255)"),
				("keyCode", AnyInt));
		}

		[Test]
		public void Attributes_NarrowTheLimits()
		{
			AssertFields(typeof(TestTypes.Limits),
				("whole", "#number(min: -5, max: 5)"),
				("wholeLimitsOfFloat", "#decimal(min: -5, max: 5)"),
				// 0.3 as a float is a little above 0.3, and 0.1 too
				("single", "#decimal(min: 0.1, max: 0.30000001192092896)"),
				("real", "#decimal(min: 0.1, max: 0.3)"),
				("unitySingle", "#decimal(min: 0.1, max: 0.30000001192092896)"),
				("unityReal", "#decimal(min: 0.1, max: 0.30000001192092896)"),
				("unityWhole", "#number(min: -1, max: 2)"),
				("unityLarge", "#number(min: 0, max: 2147483647)"),
				("minimum", "#number(min: 3, max: 2147483647)"),
				("singleMinimum", "#decimal(min: 0.1, max: 3.4028235677973E+38)"),
				("both", "#number(min: 1, max: 9)"),
				("ours", "#number(min: 0, max: 5)"),
				("everything", "#number"),
				("unsigned", "#number(min: 0, max: 9223372036854775808)"),
				("unsignedSmall", "#number(min: 5, max: 9)"),
				("unsignedReal", "#number(min: 1000000000000000000, max: 10000000000000000000)"),
				("unsignedMinimum", "#number(min: 3, max: 18446744073709551615)"),
				("listed", "[ #number(min: 1, max: 3) ]"),
				("rarity", "#number(min: 1, max: 3)"),
				("shortText", "#string(empty: true, max: 3)"),
				("texts", "[ #string(min: 2, max: 3) ]"));
		}

		[Test]
		public void Members_AreThoseThatJsonUtilityReads()
		{
			AssertFields(typeof(TestTypes.Members),
				("fromBase", AnyInt),
				("hiddenInBase", AnyInt),
				("marked", AnyInt),
				("own", "#string(empty: true)"),
				("hidden", AnyInt),
				("<Automatic>k__BackingField", AnyInt),
				("empty", "#flexible {}"));
		}

		[Test]
		public void Unique_NamesTheKey()
		{
			var text = TextOf(typeof(TestTypes.Unique));

			StringAssert.Contains($"\"numbers\": #unique [ {AnyInt} ]", text);
			StringAssert.Contains("\"texts\": #unique [ #string(empty: true) ]", text);
			StringAssert.Contains("\"items\": #unique(\"id\") [ #flexible {", text);
			StringAssert.Contains("\"cells\": #unique(\"x\") [ #flexible {", text);
			StringAssert.Contains("\"trees\": #unique(\"value\") [ #anchor(Tree) #flexible {", text);
		}

		[Test]
		public void TypeUsedTwice_IsWrittenOnce()
		{
			var text = TextOf(typeof(TestTypes.GenericFields));

			StringAssert.Contains("\"point\": #anchor(Document_Point) #flexible {", text);
			StringAssert.Contains("\"samePoint\": #ref(Document_Point)", text);
			StringAssert.DoesNotContain("#anchor(Point)", text, "One use, inside the document.");
		}

		[Test]
		public void TypeInItself_IsAReference()
		{
			Assert.AreEqual($"#anchor(Tree) #flexible {{\n\t\"value\": {AnyInt},\n\t\"children\": [ #ref(Tree) ]\n}}\n", TextOf(typeof(TestTypes.Tree)));
			StringAssert.Contains("\"first\": #nullable #ref(First)", TextOf(typeof(TestTypes.First)));
		}

		[Test]
		public void SameNames_GetNumbers()
		{
			var text = TextOf(typeof(SameNames));

			StringAssert.Contains("#anchor(Point) ", text);
			StringAssert.Contains("#anchor(Point_2) ", text);
			StringAssert.Contains("\"d\": #ref(Point_2)", text);
		}

		private class SameNames
		{
			public TestTypes.Point a;
			public Point b;
			public TestTypes.Point c;
			public Point d;
		}

		[Serializable]
		private struct Point
		{
			public float z;
		}

		#region Errors

		[Test]
		public void FieldsThatJsonUtilitySkips_AreErrors()
		{
			AssertEveryFieldHasAnError(typeof(BadTypes.SkippedFields), 23);
			AssertEveryFieldHasAnError(typeof(BadTypes.UnsupportedFields), 9);
		}

		[Test]
		public void LimitsThatDoNotFit_AreErrors() => AssertEveryFieldHasAnError(typeof(BadTypes.BadLimits), 21);

		[Test]
		public void KeysThatCanNotBeCompared_AreErrors() => AssertEveryFieldHasAnError(typeof(BadTypes.BadUnique), 4);

		[TestCase(typeof(BadTypes.Self), "Self.self: JsonUtility skips a field that has the type of its own class. A List<Self> works. [NonSerialized] leaves the field out.")]
		[TestCase(typeof(BadTypes.SelfThroughBase), "SelfThroughBase.derived: JsonUtility skips a field that has the type of its own class.")]
		[TestCase(typeof(BadTypes.EndlessA), "EndlessA: no document could ever end: EndlessA.b -> EndlessB.a -> EndlessA.")]
		[TestCase(typeof(BadTypes.SameName), "SameName.number: a base class has a field of this name too")]
		[TestCase(typeof(BadTypes.Nested), "Nested.holders[].date: JsonUtility skips DateTime.")]
		[TestCase(typeof(BadTypes.AbstractType), "AbstractType: JsonUtility can't make this type (AbstractType).")]
		[TestCase(typeof(TestTypes.Document<>), "[assembly: JsonSchema(typeof(Document<...>))]")]
		[TestCase(typeof(TestTypes.Document<DateTime>), "Document<DateTime>.data: JsonUtility skips DateTime.")]
		[TestCase(typeof(List<int>), "List<Int32>: JsonUtility reads only a class or struct of yours as a whole document.")]
		[TestCase(typeof(int), "Int32: JsonUtility reads only a class or struct")]
		[TestCase(typeof(string), "String: JsonUtility reads only a class or struct")]
		[TestCase(typeof(TestTypes.Rarity), "Rarity: JsonUtility reads only a class or struct")]
		[TestCase(typeof(Rect), "Rect: JsonUtility reads only a class or struct")]
		[TestCase(typeof(DateTime), "DateTime: JsonUtility skips DateTime.")]
		[TestCase(typeof(ScriptableObject), "ScriptableObject: JsonUtility.FromJson can't make Unity objects.")]
		public void Type_IsAnError(Type type, string message)
		{
			var errors = new List<string>();

			Assert.IsFalse(JsonSchemaGenerator.TryWriteText(type, errors, out var text));
			Assert.IsNull(text);
			Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
			StringAssert.Contains(message, errors[0]);
		}

		// Whatever the number of errors, each names its field
		private static void AssertEveryFieldHasAnError(Type type, int count)
		{
			var errors = new List<string>();
			Assert.IsFalse(JsonSchemaGenerator.TryWriteText(type, errors, out _));

			var all = string.Join("\n", errors);
			var fields = type.GetFields((System.Reflection.BindingFlags)(16 | 32 | 4)).Where(field => field.IsNotSerialized == false).ToList();

			foreach (var field in fields)
				Assert.AreEqual(1, errors.Count(error => error.StartsWith($"{type.Name}.{field.Name}:") || error.StartsWith($"{type.Name}.{field.Name}[]:")),
					$"{field.Name} in\n{all}");

			Assert.AreEqual(count, fields.Count);
			Assert.AreEqual(count, errors.Count, all);
		}

		#endregion

		private static string TextOf(Type type)
		{
			var errors = new List<string>();
			Assert.IsTrue(JsonSchemaGenerator.TryWriteText(type, errors, out var text), string.Join("\n", errors));

			using var schema = TestUtils.CompileSchema(text);

			return text;
		}

		private static void AssertFields(Type type, params (string Name, string Tag)[] fields)
		{
			var expected = string.Join(",\n", fields.Select(field => $"\t\"{field.Name}\": {field.Tag}"));

			Assert.AreEqual($"#flexible {{\n{expected}\n}}\n", TextOf(type));
		}
	}
}
