using System;
using System.Collections.Generic;
using System.Globalization;

namespace Saesentsessis.Json.Schema.Authoring
{
	// What makes a tree of nodes impossible to compile
	internal static partial class JsonSchemaNodeCompiler
	{
		/// <summary>The first error of the schema or of the assets it refers to. Doesn't compile anything.</summary>
		public static bool TryFindError(IJsonSchemaNode root, out string error)
		{
			error = root is JsonReferenceSchema
				? "The root can't be a reference to another schema."
				: FindError(root, new ErrorSearch(null, new HashSet<JsonSchemaDescriptorAsset>()));

			return error != null;
		}

		private static string FindError(IJsonSchemaNode node, in ErrorSearch search)
		{
			switch (node)
			{
				case null:
					return AtPlace("no type is chosen.", search);
				case JsonArraySchema array:
					return FindError(array.Element, search, "[]") ?? AtPlace(FindUniqueError(array), search);
				case JsonObjectSchema obj:
					return FindDuplicateKey(obj, search) ??
					       FindError(obj.Required, search) ??
					       FindError(obj.Optional, search);
				case JsonReferenceSchema reference:
					return FindError(reference, search);
				case JsonNumberSchema number:
					return AtPlace(FindLimitError(number), search);
				case JsonStringSchema text:
					return AtPlace(FindLimitError(text), search);
				default:
					return null;
			}
		}

		private static string FindError(ReadOnlySpan<JsonSchemaProperty> properties, in ErrorSearch search)
		{
			foreach (var property in properties)
			{
				var error = FindError(property.Value, search, "." + property.Key);

				if (error != null)
					return error;
			}

			return null;
		}

		private static string FindError(IJsonSchemaNode child, in ErrorSearch search, string step)
		{
			search.Path.Add(step);
			var error = FindError(child, search);
			search.Path.RemoveAt(search.Path.Count - 1);

			return error;
		}

		// An imported file has been checked by its importer
		private static string FindError(JsonReferenceSchema reference, in ErrorSearch search)
		{
			if (reference.Reference == null)
				return AtPlace("the reference is empty.", search);

			if (reference.Reference is not JsonSchemaDescriptorAsset asset ||
			    search.Visited.Add(asset) == false)
				return null;

			return IsReferenceLoop(asset)
				? $"\"{asset.name}\" only refers back to itself."
				: FindError(asset.Root, new ErrorSearch(asset.name, search.Visited));
		}

		private static string FindDuplicateKey(JsonObjectSchema obj, in ErrorSearch search)
		{
			var keys = new HashSet<string>(StringComparer.Ordinal);

			foreach (var property in obj.Required)
			{
				if (keys.Add(property.Key ?? string.Empty) == false)
					return DuplicateKey(property.Key, search);
			}

			foreach (var property in obj.Optional)
			{
				if (keys.Add(property.Key ?? string.Empty) == false)
					return DuplicateKey(property.Key, search);
			}

			return null;
		}

		// The limits that a .uvjsonschema can't have either
		private static string FindLimitError(JsonNumberSchema number)
		{
			var hasMin = (number.Options & JsonNumberOptions.MinBound) != 0;
			var hasMax = (number.Options & JsonNumberOptions.MaxBound) != 0;

			if (number.IsUnsigned)
			{
				var (lowest, highest) = (UnsignedMin(number), UnsignedMax(number));

				return lowest > highest
					? $"the minimum {lowest.ToString(CultureInfo.InvariantCulture)} is above the maximum {highest.ToString(CultureInfo.InvariantCulture)}."
					: null;
			}

			if ((number.Options & JsonNumberOptions.WholeNumber) != 0)
			{
				return hasMin && hasMax && number.Min > number.Max
					? $"the minimum {Text(number.Min)} is above the maximum {Text(number.Max)}."
					: null;
			}

			var min = BitConverter.Int64BitsToDouble(number.Min);
			var max = BitConverter.Int64BitsToDouble(number.Max);

			if (hasMin && IsFinite(min) == false)
				return "the minimum isn't a finite number.";

			if (hasMax && IsFinite(max) == false)
				return "the maximum isn't a finite number.";

			return hasMin && hasMax && min > max ? $"the minimum {Text(min)} is above the maximum {Text(max)}." : null;
		}

		// A limit that is switched off excludes nothing
		private static ulong UnsignedMin(JsonNumberSchema number)
		{
			return (number.Options & JsonNumberOptions.MinBound) != 0 ? unchecked((ulong)number.Min) : ulong.MinValue;
		}

		private static ulong UnsignedMax(JsonNumberSchema number)
		{
			return (number.Options & JsonNumberOptions.MaxBound) != 0 ? unchecked((ulong)number.Max) : ulong.MaxValue;
		}

		private static string FindLimitError(JsonStringSchema text)
		{
			var canBeEmpty = (text.Options & JsonStringOptions.CanBeEmpty) != 0;
			var hasMin = (text.Options & JsonStringOptions.MinLength) != 0;
			var hasMax = (text.Options & JsonStringOptions.MaxLength) != 0;

			if (hasMin && canBeEmpty)
				return "a string that can be empty can't have a minimum length.";

			if (hasMin && text.MinLength == 0)
				return "a minimum length of 0 changes nothing. \"Can Be Empty\" allows empty strings.";

			if (hasMin && text.MinLength > int.MaxValue || hasMax && text.MaxLength > int.MaxValue)
				return $"a length limit can't be above {Text(int.MaxValue)}.";

			if (hasMin && hasMax && text.MinLength > text.MaxLength)
				return $"the minimum length {Text(text.MinLength)} is above the maximum {Text(text.MaxLength)}.";

			return hasMax && text.MaxLength == 0 && canBeEmpty == false
				? "a maximum length of 0 needs \"Can Be Empty\"."
				: null;
		}

		private static bool IsFinite(double value) => double.IsNaN(value) == false && double.IsInfinity(value) == false;

		private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

		private static string Text(double value) => value.ToString("R", CultureInfo.InvariantCulture);

		private static string AtPlace(string error, in ErrorSearch search)
		{
			if (error == null)
				return null;

			var path = string.Concat(search.Path).TrimStart('.');

			if (search.AssetName == null)
				return (path.Length == 0 ? "Root" : path) + ": " + error;

			return $"\"{search.AssetName}\", {(path.Length == 0 ? "root" : path)}: {error}";
		}

		private static string DuplicateKey(string key, in ErrorSearch search)
		{
			var place = search.Path.Count == 0
				? "the root object"
				: "the object at " + string.Concat(search.Path).TrimStart('.');
			var owner = search.AssetName == null ? string.Empty : $" of \"{search.AssetName}\"";

			return $"Key \"{key}\" is declared twice in {place}{owner}.";
		}

		// The root of each asset is a reference to the next one, and there is no schema at the end
		private static bool IsReferenceLoop(JsonSchemaDescriptorAsset asset)
		{
			var passed = new HashSet<JsonSchemaDescriptorAsset>();

			while (asset.Root is JsonReferenceSchema { Reference: JsonSchemaDescriptorAsset next } && next != null)
			{
				if (passed.Add(asset) == false)
					return true;

				asset = next;
			}

			return false;
		}

		private readonly struct ErrorSearch
		{
			/// <summary>Null in the schema that the search started from.</summary>
			public readonly string AssetName;
			public readonly HashSet<JsonSchemaDescriptorAsset> Visited;
			public readonly List<string> Path;

			public ErrorSearch(string assetName, HashSet<JsonSchemaDescriptorAsset> visited)
			{
				AssetName = assetName;
				Visited = visited;
				Path = new List<string>();
			}
		}
	}
}
