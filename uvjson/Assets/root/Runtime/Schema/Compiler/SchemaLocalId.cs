namespace Saesentsessis.Json.Schema.Compiler
{
	/// <summary>
	/// Stands for a node that isn't known yet, until the end of its file. Ids are negative, and the first one is -1, so
	/// <c>~id</c> is the index in <see cref="SchemaCompilerTables.LocalIds"/>.
	/// </summary>
	internal struct SchemaLocalId
	{
		/// <summary>A node or another id, or <see cref="NativeJsonSchema.InvalidNodeIndex"/> if only the name is known.</summary>
		public int Target;

		/// <summary>In <see cref="SchemaCompilerTables.Names"/>, or -1.</summary>
		public int Name;

		/// <summary>The node at the end of the chain, once somebody followed it. Every id of a chain gets it, so no chain is walked twice.</summary>
		public int Resolved;
	}
}
