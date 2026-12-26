using System;
using System.Text;

namespace Saesentsessis.Json.Schema.Authoring
{
	// Arrays with unique elements. Follows the rules of #unique in ParseJsonSchemaJob
	internal static partial class JsonSchemaNodeCompiler
	{
		/// <summary>
		/// <see cref="RuntimeJsonSchemaNode.UniquePropertyIndex"/> without a key. Below it, until the references are resolved:
		/// the offset of the key.
		/// </summary>
		private const int NoUniqueKey = -1;

		private static string FindUniqueError(JsonArraySchema array)
		{
			if (array.EnforceUniqueElements == false)
				return null;

			var element = FollowReferences(array.Element, out var file);

			// Compiling reports it
			if (file != null && file.RuntimeSchema.IsCreated == false)
				return null;

			var key = array.UniqueKey;
			var type = TypeOf(element, file);

			if (type == JsonSchemaType.Array)
				return "arrays can't be compared, so \"Unique Elements\" doesn't work for them.";

			if (type == JsonSchemaType.Any)
				return "values of any type can't be compared, so \"Unique Elements\" doesn't work for them.";

			if (type != JsonSchemaType.Object)
				return key.Length == 0 ? null : "\"Unique Key\" is only for arrays of objects.";

			var isDeclared = file != null
				? TryGetTypeOfKey(file, key, out type)
				: TryGetTypeOfKey((JsonObjectSchema)element, key, out type);

			if (isDeclared == false)
			{
				return key.Length == 0
					? "objects are compared by one of their keys: set \"Unique Key\"."
					: $"the elements have no key \"{key}\" to compare.";
			}

			return type is JsonSchemaType.Number or JsonSchemaType.String
				? null
				: $"the unique key \"{key}\" has to be a number or a string.";
		}

		// What the references lead to: a node, or null and the imported file if there is one
		private static IJsonSchemaNode FollowReferences(IJsonSchemaNode node, out JsonSchemaDescriptor file)
		{
			file = null;

			while (node is JsonReferenceSchema reference)
			{
				if (reference.Reference == null)
					return null;

				if (reference.Reference is not JsonSchemaDescriptorAsset asset)
				{
					file = reference.Reference;
					return null;
				}

				// An error of its own, but this may be the first to come across it
				if (IsReferenceLoop(asset))
					return null;

				node = asset.Root;
			}

			return node;
		}

		private static JsonSchemaType TypeOf(IJsonSchemaNode node, JsonSchemaDescriptor file)
		{
			if (file == null)
				return node?.Type ?? JsonSchemaType.None;

			// The root is the last node
			var nodes = file.RuntimeSchema.Nodes;
			return nodes[nodes.Length - 1].Type;
		}

		private static bool TryGetTypeOfKey(JsonObjectSchema obj, string key, out JsonSchemaType type)
		{
			return TryGetTypeOfKey(obj.Required, key, out type) || TryGetTypeOfKey(obj.Optional, key, out type);
		}

		private static bool TryGetTypeOfKey(ReadOnlySpan<JsonSchemaProperty> properties, string key, out JsonSchemaType type)
		{
			type = JsonSchemaType.None;

			foreach (var property in properties)
			{
				if (string.Equals(property.Key ?? string.Empty, key, StringComparison.Ordinal) == false)
					continue;

				var value = FollowReferences(property.Value, out var file);

				if (file == null || file.RuntimeSchema.IsCreated)
					type = TypeOf(value, file);

				return true;
			}

			return false;
		}

		private static bool TryGetTypeOfKey(JsonSchemaDescriptor file, string key, out JsonSchemaType type)
		{
			ref readonly var schema = ref file.RuntimeSchema;

			var element = schema.Nodes[schema.Nodes.Length - 1];
			var text = Encoding.UTF8.GetBytes(key);

			for (var i = element.RequiredPropertiesCount + element.OptionalPropertiesCount - 1; i >= 0; i--)
			{
				var property = schema.Properties[element.PropertiesStartIndex + i];

				if (schema.Keys.AsReadOnlySpan().Slice(property.KeyOffset, property.KeyLength).SequenceEqual(text) == false)
					continue;

				type = schema.Nodes[property.NodeIndex].Type;
				return true;
			}

			type = JsonSchemaType.None;
			return false;
		}

		private static int AddUniqueKey(JsonArraySchema array, ref SharedContext sharedCtx)
		{
			if (array.EnforceUniqueElements == false ||
			    TypeOf(FollowReferences(array.Element, out var file), file) != JsonSchemaType.Object)
				return NoUniqueKey;

			// The element declares the same key, so it has the same offset
			return NoUniqueKey - 1 - CreateProperty(array.UniqueKey, 0, ref sharedCtx).KeyOffset;
		}

		// The key becomes the index of the element's property. TryFindError has made sure that there is one
		private static void ResolveUniqueKeys(ref SharedContext sharedCtx)
		{
			ref var nodes = ref sharedCtx.Nodes;

			for (var i = 0; i < nodes.Length; i++)
			{
				var node = nodes[i];

				if (node.Type != JsonSchemaType.Array || node.UniquePropertyIndex >= NoUniqueKey)
					continue;

				var element = nodes[node.ArrayElementSchemaIndex];
				var keyOffset = NoUniqueKey - 1 - node.UniquePropertyIndex;
				var index = 0;

				while (sharedCtx.Properties[element.PropertiesStartIndex + index].KeyOffset != keyOffset)
					index++;

				nodes[i] = RuntimeJsonSchemaNode.CreateArray(node.ArrayElementSchemaIndex, true, index).WithNullable(node.IsNullable);
			}
		}
	}
}
