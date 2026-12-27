using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Results;
using UnityEditor;

namespace Saesentsessis.Tests.Editor.Json.Schema.Authoring
{
	// Limits of numbers and strings: the same ones are errors as in a .uvjsonschema
	public partial class InspectorAuthoringTests
	{
		private const JsonNumberOptions Whole = JsonNumberOptions.WholeNumber;

		[TestCase(5, 4, "the minimum 5 is above the maximum 4.")]
		[TestCase(long.MaxValue, long.MinValue, "the minimum 9223372036854775807 is above the maximum -9223372036854775808.")]
		[TestCase(5, 5, null)]
		[TestCase(long.MinValue, long.MaxValue, null)]
		public void WholeNumberLimits_AreChecked(long min, long max, string expected)
		{
			AssertRootError(CreateAsset(root => SetNumber(root, Whole | JsonNumberOptions.InRange, min, max)), expected);
		}

		[TestCase(5, 4.5, "the minimum 5 is above the maximum 4.5.")]
		[TestCase(-1.5, -2, "the minimum -1.5 is above the maximum -2.")]
		[TestCase(double.NaN, 1, "the minimum isn't a finite number.")]
		[TestCase(0, double.PositiveInfinity, "the maximum isn't a finite number.")]
		[TestCase(-2, -1.5, null)]
		[TestCase(0.5, 0.5, null)]
		[TestCase(double.MinValue, double.MaxValue, null)]
		public void DecimalLimits_AreChecked(double min, double max, string expected)
		{
			AssertRootError(CreateAsset(root => SetNumber(root, JsonNumberOptions.InRange, BitConverter.DoubleToInt64Bits(min),
				BitConverter.DoubleToInt64Bits(max))), expected);
		}

		// What is left in the field of a limit that is switched off
		[TestCase(Whole)]
		[TestCase(Whole | JsonNumberOptions.MinBound)]
		[TestCase(Whole | JsonNumberOptions.MaxBound)]
		[TestCase((JsonNumberOptions)0)]
		public void UnusedNumberLimits_AreNoError(JsonNumberOptions options)
		{
			AssertRootError(CreateAsset(root => SetNumber(root, options, 5, 4)), null);
		}

		[TestCase(JsonStringOptions.InRange, 5u, 4u, "the minimum length 5 is above the maximum 4.")]
		[TestCase(JsonStringOptions.MinLength, 0u, 0u, "a minimum length of 0 changes nothing. \"Can Be Empty\" allows empty strings.")]
		[TestCase(JsonStringOptions.MaxLength, 0u, 0u, "a maximum length of 0 needs \"Can Be Empty\".")]
		[TestCase(JsonStringOptions.CanBeEmpty | JsonStringOptions.MinLength, 3u, 0u, "a string that can be empty can't have a minimum length.")]
		[TestCase(JsonStringOptions.CanBeEmpty | JsonStringOptions.InRange, 0u, 9u, "a string that can be empty can't have a minimum length.")]
		[TestCase(JsonStringOptions.MaxLength, 0u, 2147483648u, "a length limit can't be above 2147483647.")]
		[TestCase(JsonStringOptions.MinLength, 2147483648u, 0u, "a length limit can't be above 2147483647.")]
		[TestCase(JsonStringOptions.InRange, 2147483647u, 2147483647u, null)]
		[TestCase(JsonStringOptions.CanBeEmpty | JsonStringOptions.MaxLength, 7u, 0u, null)]
		[TestCase(JsonStringOptions.InRange, 4u, 4u, null)]
		[TestCase(JsonStringOptions.MaxLength, 5u, 1u, null)]
		[TestCase(JsonStringOptions.MinLength, 5u, 1u, null)]
		[TestCase((JsonStringOptions)0, 5u, 1u, null)]
		public void StringLimits_AreChecked(JsonStringOptions options, uint min, uint max, string expected)
		{
			AssertRootError(CreateAsset(root => SetString(root, options, min, max)), expected);
		}

		[Test]
		public void LimitErrors_SayWhere()
		{
			var item = CreateAsset(root =>
			{
				SetNode(root, new JsonObjectSchema());
				AddProperty(root, "required", "name", value => SetNode(value, new JsonBooleanSchema()));
				AddProperty(root, "optional", "counts", value =>
				{
					SetNode(value, new JsonArraySchema());
					SetNumber(value.FindPropertyRelative("element"), Whole | JsonNumberOptions.InRange, 2, 1);
				});
			});
			item.name = "Item";

			AssertError(item, "counts[]: the minimum 2 is above the maximum 1.");
			AssertError(CreateArrayOf(item), "\"Item\", counts[]: the minimum 2 is above the maximum 1.");
		}

		// Ticking a limit fills in one that excludes nothing
		[TestCase(Whole, "-9223372036854775808", "9223372036854775807")]
		[TestCase((JsonNumberOptions)0, "-1.5e308", "1.5e308")]
		public void TickingNumberLimits_ExcludesNothing(JsonNumberOptions type, string low, string high)
		{
			var asset = CreateAsset(root =>
			{
				SetNumber(root, type, 0, 0);
				Tick(root, "JsonNumberSchemaDrawer", (int)(type | JsonNumberOptions.MinBound));
				Tick(root, "JsonNumberSchemaDrawer", (int)(type | JsonNumberOptions.InRange));
			});

			foreach (var json in new[] { low, "-5", "0", "5", high })
				AssertVerdict(asset, json, JsonOperationError.None);
		}

		[TestCase((JsonNumberOptions)0, 0ul, 0ul, "18446744073709551615", "-1")]
		[TestCase(JsonNumberOptions.MaxBound, 0ul, 9223372036854775808ul, "9223372036854775808", "9223372036854775809")]
		[TestCase(JsonNumberOptions.InRange, 9223372036854775808ul, ulong.MaxValue, "9223372036854775808", "9223372036854775807")]
		// Limits that a long can hold as well
		[TestCase(JsonNumberOptions.InRange, 3ul, 5ul, "5", "2")]
		public void UnsignedLimits_AreCompiled(JsonNumberOptions options, ulong min, ulong max, string valid, string invalid)
		{
			var asset = CreateAsset(root => SetUnsigned(root, Whole | options, min, max));

			AssertRootError(asset, null);
			AssertVerdict(asset, valid, JsonOperationError.None);
			Assert.AreNotEqual(JsonOperationError.None, Validate(asset, invalid));
		}

		[Test]
		public void UnsignedLimits_AreChecked()
		{
			AssertRootError(CreateAsset(root => SetUnsigned(root, Whole | JsonNumberOptions.InRange, ulong.MaxValue, 5)),
				"the minimum 18446744073709551615 is above the maximum 5.");
		}

		// The field isn't shown for decimals
		[Test]
		public void Unsigned_MeansNothingForADecimal()
		{
			var asset = CreateAsset(root => SetUnsigned(root, 0, 0, 0));

			AssertVerdict(asset, "-1.5", JsonOperationError.None);
		}

		[Test]
		public void TickingUnsignedLimits_ExcludesNothing()
		{
			var asset = CreateAsset(root =>
			{
				SetUnsigned(root, Whole, 0, 0);
				Tick(root, "JsonNumberSchemaDrawer", (int)(Whole | JsonNumberOptions.MinBound));
				Tick(root, "JsonNumberSchemaDrawer", (int)(Whole | JsonNumberOptions.InRange));
			});

			foreach (var json in new[] { "0", "5", "18446744073709551615" })
				AssertVerdict(asset, json, JsonOperationError.None);
		}

		// Ticking "Unsigned" keeps the limits that still mean something, and the others exclude as little as they did
		[TestCase(long.MinValue, long.MaxValue, true, 0ul, ulong.MaxValue)]
		[TestCase(-5, 7, true, 0ul, 7ul)]
		[TestCase(3, 9, true, 3ul, 9ul)]
		[TestCase(3, 9, false, 3ul, 9ul)]
		[TestCase(0, -1, false, 0ul, (ulong)long.MaxValue)]
		public void TickingUnsigned_KeepsTheLimits(long min, long max, bool isUnsigned, ulong expectedMin, ulong expectedMax)
		{
			var update = TypeCache.GetTypesDerivedFrom<PropertyDrawer>().Single(type => type.Name == "JsonNumberSchemaDrawer")
				.GetMethod("UpdateUnsigned", BindingFlags.NonPublic | BindingFlags.Static);

			var asset = CreateAsset(root =>
			{
				SetNumber(root, Whole | JsonNumberOptions.InRange, min, max);
				root.FindPropertyRelative("unsigned").boolValue = isUnsigned;
				update.Invoke(null, new object[]
					{ Whole | JsonNumberOptions.InRange, root.FindPropertyRelative("min"), root.FindPropertyRelative("max"), isUnsigned });
			});

			AssertRootError(asset, null);
			Assert.AreEqual(expectedMin, unchecked((ulong)((JsonNumberSchema)asset.Root).Min));
			Assert.AreEqual(expectedMax, unchecked((ulong)((JsonNumberSchema)asset.Root).Max));
		}

		// Both limits on, then the other type
		[Test]
		public void TickingWholeNumber_ExcludesNothing([Values(false, true)] bool isWhole)
		{
			var type = isWhole ? Whole : 0;
			var asset = CreateAsset(root =>
			{
				SetNumber(root, JsonNumberOptions.InRange | (isWhole ? 0 : Whole), 1, 2);
				Tick(root, "JsonNumberSchemaDrawer", (int)(JsonNumberOptions.InRange | type));
			});

			foreach (var json in new[] { "-5", "0", "5" })
				AssertVerdict(asset, json, JsonOperationError.None);
		}

		[Test]
		public void TickingStringLimits_IsNoError()
		{
			var asset = CreateAsset(root =>
			{
				SetString(root, 0, 0, 0);
				Tick(root, "JsonStringSchemaDrawer", (int)JsonStringOptions.MinLength);
				Tick(root, "JsonStringSchemaDrawer", (int)JsonStringOptions.InRange);
			});

			AssertRootError(asset, null);
			AssertVerdict(asset, "\"a\"", JsonOperationError.None);

			// To empty strings and back
			Edit(asset, root =>
			{
				Tick(root, "JsonStringSchemaDrawer", (int)(JsonStringOptions.CanBeEmpty | JsonStringOptions.InRange));
				Tick(root, "JsonStringSchemaDrawer", (int)JsonStringOptions.InRange);
			});

			AssertRootError(asset, null);
		}

		// The limit that was ticked last stays
		[TestCase(JsonStringOptions.InRange, JsonStringOptions.InRange | JsonStringOptions.CanBeEmpty, JsonStringOptions.MaxLength | JsonStringOptions.CanBeEmpty)]
		[TestCase(JsonStringOptions.CanBeEmpty, JsonStringOptions.CanBeEmpty | JsonStringOptions.MinLength, JsonStringOptions.MinLength)]
		[TestCase((JsonStringOptions)0, JsonStringOptions.CanBeEmpty | JsonStringOptions.InRange, JsonStringOptions.MaxLength | JsonStringOptions.CanBeEmpty)]
		// Both from before they excluded each other
		[TestCase(JsonStringOptions.CanBeEmpty | JsonStringOptions.MinLength, JsonStringOptions.CanBeEmpty | JsonStringOptions.InRange, JsonStringOptions.MaxLength | JsonStringOptions.CanBeEmpty)]
		public void TickingEmptyAndMinimum_KeepsOne(JsonStringOptions before, JsonStringOptions ticked, JsonStringOptions expected)
		{
			var asset = CreateAsset(root =>
			{
				SetString(root, before, 4, 9);
				Tick(root, "JsonStringSchemaDrawer", (int)ticked);
				Assert.AreEqual(expected, (JsonStringOptions)root.FindPropertyRelative("options").intValue);
			});

			AssertRootError(asset, null);
		}

		private static void SetUnsigned(SerializedProperty property, JsonNumberOptions options, ulong min, ulong max)
		{
			SetNumber(property, options, unchecked((long)min), unchecked((long)max));
			property.FindPropertyRelative("unsigned").boolValue = true;
		}

		private static void SetString(SerializedProperty property, JsonStringOptions options, uint min, uint max)
		{
			SetNode(property, new JsonStringSchema());
			property.FindPropertyRelative("options").intValue = (int)options;
			property.FindPropertyRelative("min").uintValue = min;
			property.FindPropertyRelative("max").uintValue = max;
		}

		// What the drawer does when its options field changes
		private static void Tick(SerializedProperty node, string drawer, int options)
		{
			var update = TypeCache.GetTypesDerivedFrom<PropertyDrawer>().Single(type => type.Name == drawer)
				.GetMethod("UpdateRangeValues", BindingFlags.NonPublic | BindingFlags.Static);
			var property = node.FindPropertyRelative("options");
			var before = Enum.ToObject(update.GetParameters()[1].ParameterType, property.intValue);

			property.intValue = options;
			var arguments = new List<object> { property, before, node.FindPropertyRelative("min"), node.FindPropertyRelative("max") };

			// Only of numbers
			if (node.FindPropertyRelative("unsigned") is { } unsigned)
				arguments.Add(unsigned.boolValue);

			update.Invoke(null, arguments.ToArray());
		}

		private static void AssertRootError(JsonSchemaDescriptorAsset asset, string expected)
		{
			if (expected != null)
			{
				AssertError(asset, "Root: " + expected);
				return;
			}

			Assert.IsFalse(asset.TryGetError(out var error), error);
			Assert.IsTrue(asset.RuntimeSchema.IsCreated);
		}
	}
}
