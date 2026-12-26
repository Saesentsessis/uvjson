using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Json.Schema
{
	/// <summary>
	/// Read-only view of a compiled schema, as <see cref="JsonValidator"/> takes it.
	/// </summary>
	/// <remarks>
	/// Like <see cref="Unity.Collections.NativeArray{T}.ReadOnly"/>, it doesn't own the memory: it is valid only while the schema it came from
	/// (<see cref="NativeJsonSchema.AsView"/>, e.g. through <see cref="JsonSchemaDescriptor.RuntimeSchema"/>) is alive
	/// and unchanged, also while a job that has it as a field runs. A <see cref="JsonSchemaDataBlob"/> tears its schema down on disable and on deserialization.
	/// In the Editor, validating with the view of a disposed schema throws, and so does disposing a schema while a job that has its view as a
	/// field runs. Players don't check. The pointers are never checked.
	/// Constructors are internal so fields can be added without breaking callers; get one from
	/// <see cref="NativeJsonSchema.AsView"/>.
	/// </remarks>
	[StructLayout(LayoutKind.Sequential)]
	[NativeContainer]
	[NativeContainerIsReadOnly]
	public readonly unsafe struct JsonSchemaView
	{
		[NativeDisableUnsafePtrRestriction] public readonly RuntimeJsonSchemaNode* Nodes;
		[NativeDisableUnsafePtrRestriction] public readonly RuntimeJsonSchemaProperty* Properties;

		/// <summary>
		/// UTF-8 text of the keys that <see cref="Properties"/> point into. At least 16 more bytes are readable after
		/// its <see cref="KeyByteCount"/>.
		/// </summary>
		[NativeDisableUnsafePtrRestriction] public readonly byte* Keys;

		/// <summary><see cref="SchemaKeyTables"/> of the objects, or null: keys are then searched for by their hash.</summary>
		[NativeDisableUnsafePtrRestriction] internal readonly byte* KeyTables;

		public readonly int NodeCount;
		public readonly int PropertyCount;
		public readonly int KeyByteCount;
		public readonly int RootIndex;

		private readonly JsonSchemaNeeds _needs;

#if ENABLE_UNITY_COLLECTIONS_CHECKS
		// Of the schema's nodes. The job system looks for this name
		private readonly AtomicSafetyHandle m_Safety;

		// Unity names the type in its messages by it
		private static readonly SharedStatic<int> StaticSafetyId = SharedStatic<int>.GetOrCreate<JsonSchemaView>();
#endif

		/// <summary>View whose root is the last node, as every schema compiler in this package emits it.</summary>
		internal JsonSchemaView(RuntimeJsonSchemaNode* nodes, int nodeCount, RuntimeJsonSchemaProperty* properties,
			int propertyCount, byte* keys, int keyByteCount, byte* keyTables = null, JsonSchemaNeeds needs = default)
		{
			Nodes = nodes;
			Properties = properties;
			Keys = keys;
			KeyTables = keyTables;
			NodeCount = nodeCount;
			PropertyCount = propertyCount;
			KeyByteCount = keyByteCount;
			RootIndex = nodeCount - 1;
			_needs = needs;

#if ENABLE_UNITY_COLLECTIONS_CHECKS
			m_Safety = default;
#endif
		}

#if ENABLE_UNITY_COLLECTIONS_CHECKS
		/// <summary>The same view, checked with the handle of the memory it shows.</summary>
		internal JsonSchemaView(in JsonSchemaView view, AtomicSafetyHandle safety)
		{
			this = view;
			CollectionHelper.SetStaticSafetyId<JsonSchemaView>(ref safety, ref StaticSafetyId.Data);
			m_Safety = safety;
		}

		internal AtomicSafetyHandle Safety => m_Safety;
#endif

		/// <summary>Throws if the schema is gone. Views of plain pointers have nothing to check.</summary>
		[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void CheckRead()
		{
#if ENABLE_UNITY_COLLECTIONS_CHECKS
			if (AtomicSafetyHandle.IsDefaultValue(m_Safety) == false)
				AtomicSafetyHandle.CheckReadAndThrow(m_Safety);
#endif
		}

		/// <summary>What a context for this schema needs. Slow for a view of the arrays alone, which don't say it.</summary>
		internal JsonSchemaNeeds Needs => _needs.IsKnown ? _needs : JsonSchemaNeeds.Of(Nodes, NodeCount);

		/// <summary><see cref="RootIndex"/>, or negative if any value will do.</summary>
		internal int RootToCheck => RootIndex >= 0 && Nodes[RootIndex].Type == JsonSchemaType.Any ? -1 : RootIndex;

		public bool IsCreated => Nodes != null && (uint)RootIndex < (uint)NodeCount &&
		                         (PropertyCount == 0 || (Properties != null && Keys != null));
	}
}
