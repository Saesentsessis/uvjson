using System.Runtime.InteropServices;

namespace Saesentsessis.Json.Schema.Validation.Core
{
	/// <summary>
	/// One open container of <see cref="TwoStageSchemaValidator{TUnits,TSource}"/>, in the context's depth stack.
	/// </summary>
	/// <remarks>Not nested in the validator: Burst rejects explicit layout on a struct inside a generic type.</remarks>
	[StructLayout(LayoutKind.Explicit, Size = JsonValidationContext.FrameBytes)]
	internal struct JsonSchemaFrame
	{
		/// <summary>The seen-set of an object with up to 64 properties (wider ones keep theirs in the scratch).</summary>
		[FieldOffset(0)] public ulong Seen;

		/// <summary>The container's schema node; -1 in skip mode.</summary>
		[FieldOffset(8)] public int NodeIndex;

		/// <summary>The container kind (the validator's frame constants).</summary>
		[FieldOffset(12)] public byte Kind;
	}
}
