using System;
using System.Collections.Generic;
using Saesentsessis.Json.Schema.Attributes;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using UnityEngine;

[assembly: JsonSchema(typeof(BakedCheck.Document<BakedCheck.Config>))]

/// <summary>
/// Scratch project only: the schemas made from C# types, which the build puts into the player. Lines start "NEONCHECK baked".
/// </summary>
public static class BakedCheck
{
	[Serializable, JsonSchema]
	public class Config
	{
		public int version;
		[JsonRange(0, 100)] public int discount;
		[JsonLength(min: 1, max: 5)] public string currency;
		[JsonOptional, JsonNullable] public string banner;
		[JsonUnique("id")] public List<Item> items;
		public Rarity rarity;
		public ulong large;
		public Rect area;
		// No code uses it, so High stripping would remove it from the class but not from the schema
		public short unused;
	}

	[Serializable]
	public class Item
	{
		public string id;
		public float price;
		[JsonOptional] public List<Item> parts;
	}

	[Serializable]
	public class Document<T>
	{
		public T data;
	}

	public enum Rarity : byte { Common, Rare }

	private class Unmarked
	{
	}

	private const string Fine = "{\"version\":-2147483648,\"discount\":100,\"currency\":\"EUR\",\"banner\":null,\"items\":[{\"id\":\"a\",\"price\":0.1,\"parts\":" +
	                            "[{\"id\":\"a\",\"price\":3.40282347E+38}]},{\"id\":\"\\u0062\",\"price\":-1}],\"rarity\":255,\"large\":9223372036854775807," +
	                            "\"area\":{\"serializedVersion\":\"2\",\"x\":1,\"y\":2,\"width\":3,\"height\":4},\"unused\":1,\"unknown\":[{}]}";

	// What is replaced in the document, with what, and the error
	private static readonly (string Old, string New, JsonOperationError Error)[] Changes =
	{
		("", "", JsonOperationError.None),
		("\"banner\":null,", "", JsonOperationError.None),
		("-2147483648", "-2147483649", JsonOperationError.WholeNumberIsTooSmall),
		("100", "101", JsonOperationError.WholeNumberIsTooLarge),
		("\"EUR\"", "\"\"", JsonOperationError.StringIsEmpty),
		("\"EUR\"", "\"EUROPE\"", JsonOperationError.StringLengthOutOfRange),
		("\"EUR\"", "null", JsonOperationError.ValueIsNotAString),
		("\\u0062", "\\u0061", JsonOperationError.DuplicateArrayElement),
		("255", "256", JsonOperationError.WholeNumberIsTooLarge),
		("3.40282347E+38", "3.5E+38", JsonOperationError.DecimalNumberIsTooLarge),
		("\"serializedVersion\":\"2\",", "", JsonOperationError.MissingRequiredFields),
		("\"unused\":1,", "", JsonOperationError.MissingRequiredFields),
		("[{}]", "[{}", JsonOperationError.InvalidArrayContinuation),
		("\"unknown\"", "\"version\"", JsonOperationError.DuplicateObjectKey)
	};

	public static void Run()
	{
		var mismatches = 0;

		foreach (var (old, @new, expected) in Changes)
		{
			var json = old.Length == 0 ? Fine : Fine.Replace(old, @new);
			Check(typeof(Config), json, expected, ref mismatches);
			Check(typeof(Document<Config>), "{\"data\":" + json + "}", expected, ref mismatches);
		}

		var config = JsonUtility.FromJson<Config>(Fine);

		if (config.version != int.MinValue || config.discount != 100 || config.currency != "EUR" || config.items[0].parts[0].price != float.MaxValue ||
		    config.items[1].id != "b" || (byte)config.rarity != 255 || config.large != long.MaxValue || config.area != new Rect(1, 2, 3, 4))
		{
			mismatches++;
			Debug.Log("NEONCHECK baked mismatch: JsonUtility read " + JsonUtility.ToJson(config));
		}

		if (JsonSchemas.TryGet(typeof(Unmarked), out _))
		{
			mismatches++;
			Debug.Log("NEONCHECK baked mismatch: a schema for a type that isn't marked");
		}

		Debug.Log($"NEONCHECK baked: {Changes.Length * 2 + 2} checks, {mismatches} mismatches");
	}

	private static void Check(Type type, string json, JsonOperationError expected, ref int mismatches)
	{
		var schema = JsonSchemas.For(type);
		var context = JsonValidationContext.ForSchema(schema, JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);
		JsonValidator.ValidateSchemaUtf16(json, schema, JsonValidationOptions.None, ref context, out var result);
		JsonValidator.ValidateSchemaUtf8(System.Text.Encoding.UTF8.GetBytes(json), schema, JsonValidationOptions.None, ref context, out var utf8Result);
		context.Dispose();

		if (result.ErrorCode == expected && utf8Result.ErrorCode == expected)
			return;

		mismatches++;
		Debug.Log($"NEONCHECK baked mismatch: expected {expected}, got {result.ToString(json, schema)} and {utf8Result.ErrorCode}; {json}");
	}
}
