using System.Runtime.InteropServices;

namespace Saesentsessis.Json.Schema.Validation.Core.Validators
{
	/// <summary>
	/// One open container of <see cref="TwoStageSchemaValidator{TUnits,TSource}"/>, in the context's depth stack.
	/// </summary>
	/// <remarks>Not nested in the validator: Burst rejects explicit layout on a struct inside a generic type.</remarks>
	[StructLayout(LayoutKind.Explicit, Size = JsonValidationContext.FrameBytes)]
	internal struct JsonSchemaFrame
	{
		/// <summary>
		/// The seen-set of an object with up to 64 properties (wider ones keep theirs in the scratch), or of a <c>#unique</c>
		/// array with few possible values. Of a <c>#unique(key)</c> array: where the element's key is, plus 1, or 0.
		/// Of an object in skip mode: its slot and the object it is compared with (<see cref="JsonRememberedObjects"/>).
		/// </summary>
		[FieldOffset(0)] public ulong Seen;

		/// <summary>The container's schema node; -1 in skip mode.</summary>
		[FieldOffset(8)] public int NodeIndex;

		/// <summary>The container kind (the validator's frame constants).</summary>
		[FieldOffset(12)] public byte Kind;

		/// <summary>What to do when the container closes (<see cref="HasScope"/>, <see cref="IsUniqueElement"/>), and <see cref="HasNull"/>.</summary>
		[FieldOffset(13)] public byte Flags;

		/// <summary>
		/// Of a schema object: the property expected next, one past the last key matched (0 when it opens). Keys
		/// usually come in the schema's order, so it is tried before the search. Only a guess: it wraps above 65535.
		/// Of an object in skip mode: how many of its keys were those of the object it is compared with.
		/// </summary>
		[FieldOffset(14)] public ushort NextProperty;

		/// <summary>It has a scope in the <see cref="JsonSeenSet"/>.</summary>
		public const byte HasScope = 1;

		/// <summary>An element of a <c>#unique(key)</c> array.</summary>
		public const byte IsUniqueElement = 2;

		/// <summary>A <c>#unique</c> array that had a null already.</summary>
		public const byte HasNull = 4;

		/// <summary>The key just read is a declared one whose value is <c>#any</c>. Only until the token after it.</summary>
		public const byte IsAnyValue = 8;
	}
}
