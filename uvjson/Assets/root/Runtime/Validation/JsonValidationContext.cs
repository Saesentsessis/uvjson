using System;
using System.Diagnostics;
using Saesentsessis.Json.Schema.Validation.Core.Duplicates;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Json.Schema.Validation
{
	/// <summary>
	/// Caller-owned, reusable state for <see cref="JsonValidator"/> calls. Create one per thread, pass it to every
	/// call on that thread, and dispose it once.
	/// </summary>
	/// <remarks>
	/// <para>It holds capacities and the memory they size, never per-call cursor state. A default instance is not
	/// created: validating with it fails with <see cref="JsonOperationError.InvalidContext"/>.</para>
	/// <para>Depth stack: the validators keep one frame per open container instead of recursing, <see cref="MaxDepth"/>
	/// frames, allocated by every constructor.</para>
	/// <para>Scratch: schema validation tracks which properties of an object it has seen in a bitset. Objects with up
	/// to 64 properties use a register and need no scratch; a wider object takes ceil(properties / 64) words while it
	/// is open, nested ones stacking. Create the context with <see cref="ForSchema"/> to size the scratch for a schema;
	/// without enough of it, such objects fail with <see cref="JsonOperationError.ScratchCapacityExceeded"/>.</para>
	/// <para>Seen values: to find duplicates, the validators remember the undeclared keys of every open object and the elements
	/// of every open <c>#unique</c> array, up to <see cref="SeenCapacity"/> at a time (30 bytes each). An input with more fails
	/// with <see cref="JsonOperationError.SeenCapacityExceeded"/>. Structural validation only needs them for
	/// <see cref="JsonValidationOptions.RejectDuplicateKeys"/>.</para>
	/// <para>Copies (e.g. a job field) share the memory: dispose exactly one of them, after the last use.</para>
	/// <para>Reuse a context rather than creating one per input. With <see cref="Allocator.Temp"/> on the main thread, disposing it
	/// frees nothing before the frame ends, so many of them in one frame add up.</para>
	/// </remarks>
	public unsafe struct JsonValidationContext : IDisposable
	{
		public const int DefaultMaxDepth = 64;

		/// <summary>Properties an object can have before its seen-set needs scratch.</summary>
		public const int PropertiesWithoutScratch = 64;

		/// <summary>Keys and <c>#unique</c> elements that a context has room for unless told otherwise.</summary>
		public const int DefaultSeenCapacity = 4096;

		/// <summary>Bytes of the depth stack per level (a schema validation frame; structural validation uses one).</summary>
		internal const int FrameBytes = 16;

		private int _maxDepth;
		private Allocator _allocator;
		[NativeDisableUnsafePtrRestriction] private ulong* _scratch;
		private int _scratchWords;
		[NativeDisableUnsafePtrRestriction] private byte* _stack;
		[NativeDisableUnsafePtrRestriction] private JsonSeenSet* _seenSet;

		/// <summary>
		/// A context with a depth stack and no scratch: enough for structural validation and for schemas whose objects
		/// have up to 64 properties.
		/// </summary>
		/// <param name="maxDepth">
		/// Deepest value nesting accepted. The root value is depth 1, and every array element or object property value
		/// is one deeper than its container. Deeper input fails with <see cref="JsonOperationError.ScopeDepthLimitExceeded"/>.
		/// </param>
		/// <param name="allocator">Allocator of the context's memory.</param>
		public JsonValidationContext(int maxDepth, Allocator allocator) : this(maxDepth, 0, allocator)
		{
		}

		/// <param name="maxDepth">See <see cref="JsonValidationContext(int, Allocator)"/>.</param>
		/// <param name="scratchWords">Scratch capacity in 64-bit words.</param>
		/// <param name="allocator">Allocator of the depth stack and the scratch.</param>
		public JsonValidationContext(int maxDepth, int scratchWords, Allocator allocator)
			: this(maxDepth, scratchWords, DefaultSeenCapacity, allocator)
		{
		}

		/// <param name="maxDepth">See <see cref="JsonValidationContext(int, Allocator)"/>.</param>
		/// <param name="scratchWords">Scratch capacity in 64-bit words.</param>
		/// <param name="seenCapacity">
		/// See <see cref="SeenCapacity"/>. 0 saves the memory if nothing needs it: no <c>#flexible</c> objects, no
		/// <c>#unique</c> arrays, no <see cref="JsonValidationOptions.RejectDuplicateKeys"/>.
		/// </param>
		/// <param name="allocator">Allocator of the context's memory.</param>
		public JsonValidationContext(int maxDepth, int scratchWords, int seenCapacity, Allocator allocator)
		{
			CheckArguments(maxDepth, scratchWords, seenCapacity, allocator);

			_maxDepth = maxDepth;
			_allocator = allocator;
			_scratchWords = scratchWords;
			_scratch = scratchWords > 0
				? (ulong*)UnsafeUtility.Malloc(scratchWords * (long)sizeof(ulong), UnsafeUtility.AlignOf<ulong>(), allocator)
				: null;
			_stack = maxDepth > 0
				? (byte*)UnsafeUtility.Malloc(maxDepth * (long)FrameBytes, UnsafeUtility.AlignOf<ulong>(), allocator)
				: null;
			_seenSet = maxDepth > 0 ? JsonSeenSet.Create(seenCapacity, allocator) : null;
		}

		/// <summary>
		/// A context with enough scratch for any input <paramref name="schema"/> accepts within
		/// <paramref name="maxDepth"/>: (deepest nesting) × (words of the widest object), allocated only when some
		/// object has more than <see cref="PropertiesWithoutScratch"/> properties.
		/// </summary>
		/// <param name="schema">The schema to validate against.</param>
		/// <param name="maxDepth">See <see cref="JsonValidationContext(int, Allocator)"/>.</param>
		/// <param name="allocator">Allocator of the context's memory.</param>
		/// <param name="seenCapacity">See <see cref="SeenCapacity"/>. Nothing is allocated for a schema that needs none.</param>
		public static JsonValidationContext ForSchema(in JsonSchemaView schema, int maxDepth, Allocator allocator,
			int seenCapacity = DefaultSeenCapacity)
		{
			return new JsonValidationContext(maxDepth, ScratchWordsFor(schema, maxDepth),
				schema.Needs.NeedsSeenValues ? seenCapacity : 0, allocator);
		}

		/// <summary>Scratch words <see cref="ForSchema"/> allocates for <paramref name="schema"/>.</summary>
		public static int ScratchWordsFor(in JsonSchemaView schema, int maxDepth) => ScratchWordsFor(schema.Needs, maxDepth);

		internal static int ScratchWordsFor(JsonSchemaNeeds needs, int maxDepth)
		{
			var widest = needs.WidestObject;

			return widest > PropertiesWithoutScratch ? (widest + 63) / 64 * maxDepth : 0;
		}

		public bool IsCreated => _maxDepth > 0;

		public int MaxDepth => _maxDepth;

		public Allocator Allocator => _allocator;

		/// <summary>Scratch capacity in 64-bit words.</summary>
		public int ScratchWords => _scratchWords;

		/// <summary>
		/// The most undeclared keys and <c>#unique</c> elements that can be in open objects and arrays at once, and one more
		/// for each of those objects and arrays.
		/// </summary>
		public int SeenCapacity => _seenSet != null ? _seenSet->Capacity : 0;

		internal ulong* Scratch => _scratch;

		internal JsonSeenSet* SeenSet => _seenSet;

		/// <summary>The depth stack: <see cref="FrameBytes"/> per level, <see cref="MaxDepth"/> levels.</summary>
		internal byte* Stack => _stack;

		public void Dispose()
		{
			if (_scratch != null)
				UnsafeUtility.Free(_scratch, _allocator);

			if (_stack != null)
				UnsafeUtility.Free(_stack, _allocator);

			if (_seenSet != null)
				UnsafeUtility.Free(_seenSet, _allocator);

			_scratch = null;
			_stack = null;
			_seenSet = null;
			_scratchWords = 0;
			_maxDepth = 0;
			_allocator = Allocator.Invalid;
		}

		[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS"), Conditional("UNITY_EDITOR")]
		private static void CheckArguments(int maxDepth, int scratchWords, int seenCapacity, Allocator allocator)
		{
			if (maxDepth <= 0)
				throw new ArgumentOutOfRangeException(nameof(maxDepth), "Max depth must be positive.");

			if (scratchWords < 0)
				throw new ArgumentOutOfRangeException(nameof(scratchWords), "Scratch words must not be negative.");

			// The slots are twice as many, rounded up to a power of two
			if (seenCapacity < 0 || seenCapacity > 1 << 28)
				throw new ArgumentOutOfRangeException(nameof(seenCapacity), "Seen capacity must be from 0 to 2^28.");

			if (allocator <= Allocator.None)
				throw new ArgumentException("Allocator must be a valid allocator.", nameof(allocator));
		}
	}
}
