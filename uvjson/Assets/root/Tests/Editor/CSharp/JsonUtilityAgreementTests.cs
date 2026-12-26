using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Saesentsessis.Editor.Json.Schema.CSharp;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using UnityEngine;
using Random = System.Random;

namespace Saesentsessis.Tests.Editor.Json.Schema.CSharp
{
	/// <summary>
	/// Schemas made from C# types against <see cref="JsonUtility"/> itself: it reads the same fields, its own output is accepted, and a document
	/// that is accepted comes back from it with every value that the type has a field for.
	/// </summary>
	public class JsonUtilityAgreementTests
	{
		private static readonly Type[] Types =
		{
			typeof(TestTypes.ShopConfig), typeof(TestTypes.Document<TestTypes.ShopConfig>), typeof(TestTypes.Numbers), typeof(TestTypes.Lists),
			typeof(TestTypes.UnityTypes), typeof(TestTypes.MathematicsTypes), typeof(TestTypes.Members), typeof(TestTypes.Tree),
			typeof(TestTypes.First), typeof(TestTypes.GenericFields), typeof(TestTypes.Limits), typeof(TestTypes.Unique),
			typeof(TestTypes.Optional), typeof(TestTypes.PascalDocument), typeof(TestTypes.Value)
		};

		// Values that JsonUtility would change, and some that it wouldn't
		private static readonly string[] Tokens =
		{
			"0", "-0", "1", "-1", "127", "128", "-129", "255", "256", "32768", "65535", "65536", "2147483647", "2147483648", "-2147483649", "4294967295",
			"4294967296", "9223372036854775807", "9223372036854775808", "-9223372036854775809", "18446744073709551615", "0.5", "1.0", "1e2", "0.1", "0.3",
			"0.30000001192092896", "0.300000012", "3.4028235E+38", "3.4028236e38", "1e39", "1e308", "1e309", "1e-400", "true", "false", "null", "\"\"",
			"\"5\"", "\"true\"", "\"text\"", "\"\\u0041\\n\"", "\"\u0416\""
		};

		[TestCaseSource(nameof(Types))]
		public void Fields_AreThoseThatJsonUtilityWrites(Type type)
		{
			var node = ReadType(type);
			var instance = Fill(node, type, new Random(1), 2, false);

			AssertSameFields(node, TestJson.Parse(JsonUtility.ToJson(instance)), type.Name);
		}

		private static void AssertSameFields(JsonTypeNode node, object json, string path)
		{
			switch (node)
			{
				case JsonObjectNode type:
					var written = ((TestJson.Object)json).Select(pair => pair.Key)
						.Where(key => key != UnityValueShapes.VersionKey || type.TryGetField(key, out _));

					// Types that contain each other end where JsonUtility stops
					if (path.Split('.').Length > 8)
						return;

					CollectionAssert.AreEquivalent(type.Fields.Select(field => field.Name), written, path);

					foreach (var field in type.Fields)
					{
						((TestJson.Object)json).TryGet(field.Name, out var value);

						AssertSameFields(field.Node, value, $"{path}.{field.Name}");
					}

					break;
				case JsonArrayNode array:
					foreach (var element in (List<object>)json)
						AssertSameFields(array.Element, element, path + "[]");

					break;
			}
		}

		[TestCaseSource(nameof(Types))]
		public void OutputOfJsonUtility_IsAccepted(Type type)
		{
			var node = ReadType(type);
			using var schema = CompileType(type);
			var context = JsonValidationContext.ForSchema(schema.AsView(), 64, Allocator.Persistent);

			try
			{
				AssertAccepted(schema, ref context, JsonUtility.ToJson(Activator.CreateInstance(type)));

				for (var seed = 0; seed < 200; seed++)
					AssertAccepted(schema, ref context, JsonUtility.ToJson(Fill(node, type, new Random(seed), 3, true)));
			}
			finally
			{
				context.Dispose();
			}
		}

		[TestCaseSource(nameof(Types))]
		public void AcceptedDocument_IsReadWithoutLosingAValue(Type type)
		{
			var node = ReadType(type);
			using var schema = CompileType(type);
			var context = JsonValidationContext.ForSchema(schema.AsView(), 64, Allocator.Persistent);
			var random = new Random(type.Name.Length * 7919);
			var (accepted, rejected) = (0, 0);

			try
			{
				for (var i = 0; i < 1500; i++)
				{
					var document = Generate(node, random, 3);

					for (var damage = random.Next(3); damage > 0; damage--)
						document = Damage(document, random);

					var json = TestJson.Write(document);
					JsonValidator.ValidateSchemaUtf16(json, schema.AsView(), JsonValidationOptions.None, ref context, out var result);

					if (result.ErrorCode != JsonOperationError.None)
					{
						rejected++;
						continue;
					}

					accepted++;
					AssertSameValues(node, document, TestJson.Parse(JsonUtility.ToJson(JsonUtility.FromJson(json, type))), $"{type.Name} in {json}");
				}
			}
			finally
			{
				context.Dispose();
			}

			Assert.Greater(accepted, 300);
			Assert.Greater(rejected, 300);
		}

		// The schema has nothing to say about unknown keys, and this is valid JSON. It is the only such case, and JsonUtility does report it
		[Test]
		public void NumberTooLargeInAnUnknownKey_MakesJsonUtilityThrow()
		{
			const string json = "{\"x\":1,\"y\":2,\"unknown\":1e309}";
			using var schema = CompileType(typeof(TestTypes.Point));
			var context = JsonValidationContext.ForSchema(schema.AsView(), 64, Allocator.Persistent);
			AssertAccepted(schema, ref context, json);
			context.Dispose();

			Assert.Throws<ArgumentException>(() => JsonUtility.FromJson<TestTypes.Point>(json));
		}

		[TestCase("{\"data\":{\"serializedVersion\":\"2\",\"x\":1.5,\"y\":2,\"width\":3,\"height\":4}}", 1.5f, JsonOperationError.None)]
		[TestCase("{\"data\":{\"x\":1.5,\"y\":2,\"width\":3,\"height\":4}}", 0, JsonOperationError.MissingRequiredFields)]
		public void Rect_NeedsItsVersion(string json, float x, JsonOperationError expected)
		{
			Assert.AreEqual(x, JsonUtility.FromJson<TestTypes.Document<Rect>>(json).data.x);
			Assert.AreEqual(expected, Validate(typeof(TestTypes.Document<Rect>), json));
		}

		// The first 16 layers become all 32
		[TestCase("{\"data\":{\"serializedVersion\":\"2\",\"m_Bits\":65535}}", 0xFFFF, JsonOperationError.None)]
		[TestCase("{\"data\":{\"m_Bits\":65535}}", -1, JsonOperationError.MissingRequiredFields)]
		public void LayerMask_NeedsItsVersion(string json, int mask, JsonOperationError expected)
		{
			Assert.AreEqual(mask, JsonUtility.FromJson<TestTypes.Document<LayerMask>>(json).data.value);
			Assert.AreEqual(expected, Validate(typeof(TestTypes.Document<LayerMask>), json));
		}

		private static JsonOperationError Validate(Type documentType, string json)
		{
			using var schema = CompileType(documentType);
			var context = JsonValidationContext.ForSchema(schema.AsView(), 64, Allocator.Persistent);
			JsonValidator.ValidateSchemaUtf16("{\"configVersion\":\"\"," + json.Substring(1), schema.AsView(), JsonValidationOptions.None, ref context, out var result);
			context.Dispose();

			return result.ErrorCode;
		}

		private static void AssertAccepted(in NativeJsonSchema schema, ref JsonValidationContext context, string json)
		{
			JsonValidator.ValidateSchemaUtf16(json, schema.AsView(), JsonValidationOptions.None, ref context, out var result);

			Assert.AreEqual(JsonOperationError.None, result.ErrorCode, $"{result.ToString(json, schema.AsView())}\n{json}");
		}

		private static void AssertSameValues(JsonTypeNode node, object expected, object actual, string message)
		{
			switch (node)
			{
				case JsonObjectNode type:
					var document = (TestJson.Object)expected;

					foreach (var field in type.Fields)
					{
						Assert.IsTrue(((TestJson.Object)actual).TryGet(field.Name, out var value), message);

						if (field.Name == UnityValueShapes.VersionKey)
							continue;

						if (document.TryGet(field.Name, out var original) == false)
							Assert.IsTrue(field.IsOptional, message);
						else if (original is "null")
							Assert.IsTrue(field.IsNullable, message);
						else
							AssertSameValues(field.Node, original, value, $"{field.Name} of {message}");
					}

					break;
				case JsonArrayNode array:
					var (expectedList, actualList) = ((List<object>)expected, (List<object>)actual);
					Assert.AreEqual(expectedList.Count, actualList.Count, message);

					for (var i = 0; i < expectedList.Count; i++)
						AssertSameValues(array.Element, expectedList[i], actualList[i], message);

					break;
				case JsonValueNode value:
					var (left, right) = ((string)expected, (string)actual);

					if (value.Tag.StartsWith("#number"))
						Assert.AreEqual(BigInteger.Parse(left), BigInteger.Parse(right), message);
					else if (value.Tag.StartsWith("#decimal"))
						AssertSameNumber(left, right, message);
					else if (value.Tag.StartsWith("#string"))
						Assert.AreEqual(TestJson.Decode(left), TestJson.Decode(right), message);
					else
						Assert.AreEqual(left, right, message);

					break;
			}
		}

		// The type isn't known here, so the precision of a float is enough
		private static void AssertSameNumber(string expected, string actual, string message)
		{
			var left = double.Parse(expected, CultureInfo.InvariantCulture);
			var right = double.Parse(actual, CultureInfo.InvariantCulture);

			Assert.IsFalse(double.IsInfinity(right) || double.IsNaN(right), message);
			Assert.LessOrEqual(Math.Abs(left - right), Math.Max(Math.Abs(left) * 1.2e-7, 1.5e-45), message);
		}

		#region Instances

		private static object Fill(JsonTypeNode node, Type type, Random random, int depth, bool isRandom)
		{
			switch (node)
			{
				case JsonObjectNode shape:
					var instance = Activator.CreateInstance(type);

					if (UnityValueShapes.TryGet(type, out _, out _))
						return isRandom ? JsonUtility.FromJson(TestJson.Write(Generate(node, random, depth)), type) : instance;

					foreach (var field in shape.Fields)
					{
						var info = FindField(type, field.Name);

						// JsonUtility writes the objects that aren't there itself, down to its own limit
						if (depth > 0 || field.Node is not JsonObjectNode)
							info.SetValue(instance, Fill(field.Node, info.FieldType, random, depth - 1, isRandom));
					}

					return instance;
				case JsonArrayNode array:
					var elementType = type.IsArray ? type.GetElementType() : type.GetGenericArguments()[0];
					var count = depth <= 0 ? 0 : isRandom && array.IsUnique == false ? random.Next(3) : 1;
					var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(elementType));

					for (var i = 0; i < count; i++)
						list.Add(Fill(array.Element, elementType, random, depth - 1, isRandom));

					return type.IsArray ? list.GetType().GetMethod("ToArray")!.Invoke(list, null) : list;
				default:
					var token = GenerateValue(((JsonValueNode)node).Tag, random);

					if (type.IsEnum)
						return Enum.ToObject(type, long.Parse(token));

					if (type == typeof(char))
						return (char)int.Parse(token);

					if (type == typeof(string))
						return TestJson.Decode(token);

					// The largest float that is allowed is written with fewer digits than it has
					return type == typeof(float)
						? (float)double.Parse(token, CultureInfo.InvariantCulture)
						: Convert.ChangeType(token, type, CultureInfo.InvariantCulture);
			}
		}

		private static FieldInfo FindField(Type type, string name)
		{
			for (; type != null; type = type.BaseType)
			{
				if (type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) is { } field)
					return field;
			}

			throw new ArgumentException(name);
		}

		#endregion

		#region Documents

		private static object Generate(JsonTypeNode node, Random random, int depth)
		{
			switch (node)
			{
				case JsonObjectNode type:
					var result = new TestJson.Object();

					foreach (var field in type.Fields)
					{
						var isDeep = depth <= 0 && field.Node is JsonObjectNode;

						if (field.IsOptional && (isDeep || random.Next(3) == 0))
							continue;

						var value = field.IsNullable && (isDeep || random.Next(3) == 0) ? "null" : Generate(field.Node, random, depth - 1);
						result.Add(new KeyValuePair<string, object>(field.Name, value));
					}

					return result;
				case JsonArrayNode array:
					var list = new List<object>();

					for (var count = depth <= 0 ? 0 : random.Next(3); count > 0; count--)
						list.Add(Generate(array.Element, random, depth - 1));

					return list;
				default:
					return GenerateValue(((JsonValueNode)node).Tag, random);
			}
		}

		private static string GenerateValue(string tag, Random random)
		{
			if (tag.StartsWith("#string"))
			{
				var length = random.Next((int)(LimitOf(tag, "min") ?? 0), (int)(LimitOf(tag, "max") ?? 8) + 1);
				return "\"" + string.Concat(Enumerable.Range(0, length).Select(_ => new[] { "a", "Z", "\\n", "\\\"", "\\u0416", "\u0416", " " }[random.Next(7)])) + "\"";
			}

			if (tag == JsonSchemaTextWriter.BooleanTag)
				return random.Next(2) == 0 ? "true" : "false";

			if (tag.StartsWith("#number"))
			{
				var min = BigInteger.Parse(TextOfLimit(tag, "min") ?? long.MinValue.ToString());
				var max = BigInteger.Parse(TextOfLimit(tag, "max") ?? long.MaxValue.ToString());

				return (random.Next(4) switch
				{
					0 => min,
					1 => max,
					_ => min + (max - min) * random.Next(1001) / 1000
				}).ToString();
			}

			var (low, high) = (LimitOf(tag, "min") ?? -1e300, LimitOf(tag, "max") ?? 1e300);

			return (random.Next(5) switch
			{
				// Rounded to a float they have to stay within the limits
				0 => low,
				1 => high,
				2 => Math.Min(Math.Max(random.NextDouble(), low), high),
				_ => low / 2 + high / 2 + (high / 2 - low / 2) * (random.NextDouble() * 1.8 - 0.9)
			}).ToString("R", CultureInfo.InvariantCulture);
		}

		private static double? LimitOf(string tag, string name)
		{
			return TextOfLimit(tag, name) is { } text ? double.Parse(text, CultureInfo.InvariantCulture) : (double?)null;
		}

		private static string TextOfLimit(string tag, string name)
		{
			var match = Regex.Match(tag, name + ": ([^,)]+)");
			return match.Success ? match.Groups[1].Value : null;
		}

		private static object Damage(object document, Random random)
		{
			switch (document)
			{
				case TestJson.Object { Count: > 0 } pairs when random.Next(5) > 0:
				{
					var index = random.Next(pairs.Count);
					var pair = pairs[index];

					switch (random.Next(8))
					{
						case 0:
							pairs.RemoveAt(index);
							break;
						case 1:
							var token = Tokens[random.Next(Tokens.Length)];
							// See NumberTooLargeInAnUnknownKey_MakesJsonUtilityThrow
							pairs.Add(new KeyValuePair<string, object>(pair.Key.ToUpperInvariant() + "_", token == "1e309" ? "[1]" : token));
							break;
						case 2:
							pairs.Insert(random.Next(pairs.Count), pair);
							break;
						case 3:
							pairs.RemoveAt(index);
							pairs.Insert(0, pair);
							break;
						default:
							pairs[index] = new KeyValuePair<string, object>(pair.Key, Damage(pair.Value, random));
							break;
					}

					return pairs;
				}
				case List<object> { Count: > 0 } list when random.Next(5) > 0:
				{
					var index = random.Next(list.Count);
					list[index] = Damage(list[index], random);

					return list;
				}
				default:
					return random.Next(20) switch
					{
						0 => new TestJson.Object(),
						1 => new List<object>(),
						_ => Tokens[random.Next(Tokens.Length)]
					};
			}
		}

		#endregion

		private static JsonObjectNode ReadType(Type type)
		{
			var errors = new List<string>();
			Assert.IsTrue(JsonUtilityTypeReader.TryRead(type, errors, out var root), string.Join("\n", errors));

			return root;
		}

		private static NativeJsonSchema CompileType(Type type)
		{
			var errors = new List<string>();
			Assert.IsTrue(JsonSchemaGenerator.TryWriteText(type, errors, out var text));
			Assert.IsTrue(JsonSchemaGenerator.TryCompile(text, errors, Allocator.Persistent, out NativeJsonSchema schema), string.Join("\n", errors));

			return schema;
		}
	}
}
