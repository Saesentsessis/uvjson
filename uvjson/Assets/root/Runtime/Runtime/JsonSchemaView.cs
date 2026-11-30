using System.Runtime.InteropServices;

namespace Saesentsessis.Json.Schema.Runtime
{
	/// <summary>
	/// Unsafe, blittable view over a compiled schema, as <see cref="JsonValidator"/> takes it.
	/// </summary>
	/// <remarks>
	/// It does not own the memory and carries no safety handle: it is valid only while the schema it came from
	/// (<see cref="NativeJsonSchema.AsView"/>, e.g. through <see cref="JsonSchemaDescriptor.RuntimeSchema"/>) is alive
	/// and unchanged. A <see cref="JsonSchemaDataBlob"/> tears its schema down on disable and on deserialization.
	/// Constructors are internal so fields can be added without breaking callers; get one from
	/// <see cref="NativeJsonSchema.AsView"/>.
	/// </remarks>
	[StructLayout(LayoutKind.Sequential)]
	public readonly unsafe struct JsonSchemaView
	{
		public readonly RuntimeJsonSchemaNode* Nodes;
		public readonly RuntimeJsonSchemaProperty* Properties;
		public readonly int NodeCount;
		public readonly int PropertyCount;
		public readonly int RootIndex;

		/// <summary>View whose root is the last node, as every schema compiler in this package emits it.</summary>
		internal JsonSchemaView(RuntimeJsonSchemaNode* nodes, int nodeCount, RuntimeJsonSchemaProperty* properties,
			int propertyCount)
			: this(nodes, nodeCount, properties, propertyCount, nodeCount - 1)
		{
		}

		internal JsonSchemaView(RuntimeJsonSchemaNode* nodes, int nodeCount, RuntimeJsonSchemaProperty* properties,
			int propertyCount, int rootIndex)
		{
			Nodes = nodes;
			Properties = properties;
			NodeCount = nodeCount;
			PropertyCount = propertyCount;
			RootIndex = rootIndex;
		}

		public bool IsCreated => Nodes != null && (uint)RootIndex < (uint)NodeCount;
	}
}
