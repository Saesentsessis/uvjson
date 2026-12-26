using Unity.Mathematics;

namespace Saesentsessis.Json.Schema
{
	/// <summary>
	/// What a <see cref="JsonValidationContext"/> needs room for to validate against a schema. A schema has it from its creation, because finding it
	/// takes a look at every node.
	/// </summary>
	internal readonly unsafe struct JsonSchemaNeeds
	{
		private const uint Known = 1;
		private const uint SeenValues = 2;
		private const int WidestObjectShift = 2;

		private readonly uint _packed;

		private JsonSchemaNeeds(int widestObject, bool needsSeenValues)
		{
			_packed = Known | (needsSeenValues ? SeenValues : 0) | (uint)widestObject << WidestObjectShift;
		}

		/// <summary>False for a default one, which says nothing about the schema.</summary>
		public bool IsKnown => _packed != 0;

		/// <summary>The most properties that an object declares.</summary>
		public int WidestObject => (int)(_packed >> WidestObjectShift);

		/// <summary>Whether validation has to remember keys or elements (<see cref="JsonSeenSet"/>).</summary>
		public bool NeedsSeenValues => (_packed & SeenValues) != 0;

		public static JsonSchemaNeeds Of(RuntimeJsonSchemaNode* nodes, int nodeCount)
		{
			var widestObject = 0;
			var needsSeenValues = false;

			for (var i = 0; i < nodeCount; i++)
			{
				ref readonly var node = ref nodes[i];

				// Duplicates are only looked for among undeclared keys, also those inside #any, and the elements of #unique arrays
				switch (node.Type)
				{
					case JsonSchemaType.Any:
						needsSeenValues = true;
						break;
					case JsonSchemaType.Object:
						needsSeenValues |= node.AllowAdditionalProperties;
						widestObject = math.max(widestObject, node.RequiredPropertiesCount + node.OptionalPropertiesCount);
						break;
					case JsonSchemaType.Array:
						needsSeenValues |= node.EnforceUniqueElements;
						break;
				}
			}

			return new JsonSchemaNeeds(widestObject, needsSeenValues);
		}
	}
}
