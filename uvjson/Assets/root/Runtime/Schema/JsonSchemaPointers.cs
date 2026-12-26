namespace Saesentsessis.Json.Schema
{
	/// <summary>
	/// A <see cref="JsonSchemaView"/> without its safety handle. Elements of a native array can't be native containers, so
	/// <see cref="JsonPayload"/> keeps this.
	/// </summary>
	internal readonly unsafe struct JsonSchemaPointers
	{
		private readonly RuntimeJsonSchemaNode* _nodes;
		private readonly RuntimeJsonSchemaProperty* _properties;
		private readonly byte* _keys;
		private readonly byte* _keyTables;
		private readonly int _nodeCount;
		private readonly int _propertyCount;
		private readonly int _keyByteCount;
		private readonly JsonSchemaNeeds _needs;

		public JsonSchemaPointers(in JsonSchemaView view)
		{
			_nodes = view.Nodes;
			_properties = view.Properties;
			_keys = view.Keys;
			_keyTables = view.KeyTables;
			_nodeCount = view.NodeCount;
			_propertyCount = view.PropertyCount;
			_keyByteCount = view.KeyByteCount;
			_needs = view.Needs;
		}

		public JsonSchemaNeeds Needs => _needs;

		/// <summary>A view that nothing checks.</summary>
		public JsonSchemaView AsView() => new(_nodes, _nodeCount, _properties, _propertyCount, _keys, _keyByteCount, _keyTables, _needs);
	}
}
