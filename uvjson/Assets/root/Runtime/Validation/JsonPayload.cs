using System;
using System.Diagnostics;
using Saesentsessis.Json.Schema.Results;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Validation
{
	/// <summary>One document of a batch, with the schema it has to match, if any. See <see cref="JsonBatch"/>.</summary>
	/// <remarks>
	/// Points at the text and doesn't own it: the text and the schema have to stay until the document is validated. In the Editor, scheduling a batch
	/// throws if a schema or a <see cref="NativeArray{T}"/> of it is gone. Nothing notices if that happens while the job runs.
	/// </remarks>
	public readonly unsafe struct JsonPayload
	{
		[NativeDisableUnsafePtrRestriction] private readonly void* _data;
		private readonly int _length;
		private readonly Contents _contents;
		private readonly JsonSchemaPointers _schema;

#if ENABLE_UNITY_COLLECTIONS_CHECKS
		private readonly AtomicSafetyHandle _textSafety;
		private readonly AtomicSafetyHandle _schemaSafety;
#endif

		/// <summary>UTF-8 text that only has to be valid JSON.</summary>
		public JsonPayload(NativeArray<byte> utf8) : this((byte*)utf8.GetUnsafeReadOnlyPtr(), utf8.Length)
		{
#if ENABLE_UNITY_COLLECTIONS_CHECKS
			_textSafety = NativeArrayUnsafeUtility.GetAtomicSafetyHandle(utf8);
#endif
		}

		/// <summary>UTF-8 text that has to match <paramref name="schema"/>.</summary>
		public JsonPayload(NativeArray<byte> utf8, in JsonSchemaView schema) : this((byte*)utf8.GetUnsafeReadOnlyPtr(), utf8.Length, schema)
		{
#if ENABLE_UNITY_COLLECTIONS_CHECKS
			_textSafety = NativeArrayUnsafeUtility.GetAtomicSafetyHandle(utf8);
#endif
		}

		/// <inheritdoc cref="JsonPayload(NativeArray{byte})"/>
		public JsonPayload(NativeArray<byte>.ReadOnly utf8) : this((byte*)utf8.GetUnsafeReadOnlyPtr(), utf8.Length)
		{
		}

		/// <inheritdoc cref="JsonPayload(NativeArray{byte}, in JsonSchemaView)"/>
		public JsonPayload(NativeArray<byte>.ReadOnly utf8, in JsonSchemaView schema) : this((byte*)utf8.GetUnsafeReadOnlyPtr(), utf8.Length, schema)
		{
		}

		/// <inheritdoc cref="JsonPayload(NativeArray{byte})"/>
		public JsonPayload(byte* utf8, int length) : this(utf8, length, Contents.Utf8, default)
		{
		}

		/// <inheritdoc cref="JsonPayload(NativeArray{byte}, in JsonSchemaView)"/>
		public JsonPayload(byte* utf8, int length, in JsonSchemaView schema) : this(utf8, length, Contents.Utf8 | Contents.Schema, schema)
		{
		}

		/// <summary>UTF-16 text that only has to be valid JSON.</summary>
		/// <param name="utf16">The first char.</param>
		/// <param name="length">In chars.</param>
		public JsonPayload(ushort* utf16, int length) : this(utf16, length, Contents.Utf16, default)
		{
		}

		/// <summary>UTF-16 text that has to match <paramref name="schema"/>.</summary>
		/// <param name="utf16">The first char.</param>
		/// <param name="length">In chars.</param>
		/// <param name="schema">One that isn't created fails with <see cref="JsonOperationError.InvalidSchemaView"/>.</param>
		public JsonPayload(ushort* utf16, int length, in JsonSchemaView schema) : this(utf16, length, Contents.Utf16 | Contents.Schema, schema)
		{
		}

		private JsonPayload(void* data, int length, Contents contents, in JsonSchemaView schema)
		{
			_data = data;
			_length = length;
			_contents = contents;
			schema.CheckRead();
			_schema = new JsonSchemaPointers(schema);

#if ENABLE_UNITY_COLLECTIONS_CHECKS
			_textSafety = default;
			_schemaSafety = schema.Safety;
#endif
		}

		/// <summary>In code units: bytes for UTF-8, chars for UTF-16.</summary>
		public int Length => _length;

		public bool IsUtf16 => (_contents & Contents.Utf16) != 0;

		/// <summary>Whether the document has to match a schema, also if that turns out not to be created.</summary>
		public bool HasSchema => (_contents & Contents.Schema) != 0;

		internal long ByteCount => IsUtf16 ? _length * 2L : _length;

		internal JsonSchemaNeeds Needs => _schema.Needs;

		/// <summary>Throws if the schema or the text is gone, as far as Unity knows about them.</summary>
		[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
		internal void CheckExists()
		{
#if ENABLE_UNITY_COLLECTIONS_CHECKS
			// A job may still write the text, if the batch waits for it
			if (AtomicSafetyHandle.IsDefaultValue(_textSafety) == false)
				AtomicSafetyHandle.CheckExistsAndThrow(_textSafety);

			if (AtomicSafetyHandle.IsDefaultValue(_schemaSafety) == false)
				AtomicSafetyHandle.CheckExistsAndThrow(_schemaSafety);
#endif
		}

		/// <summary>What a context needs at most to validate this document.</summary>
		internal void GetNeeds(JsonValidationOptions options, int maxDepth, int maxSeenCapacity, out int scratchWords, out int seenCapacity)
		{
			var needsSeenValues = HasSchema ? Needs.NeedsSeenValues : (options & JsonValidationOptions.RejectDuplicateKeys) != 0;

			scratchWords = HasSchema ? JsonValidationContext.ScratchWordsFor(Needs, maxDepth) : 0;

			// Every key, element, object and array takes at least one unit, so a short document can't need all of it
			seenCapacity = needsSeenValues ? math.min(_length, maxSeenCapacity) : 0;
		}

		internal void Validate(JsonValidationOptions options, ref JsonValidationContext context, out JsonOperationResult result)
		{
			switch (_contents)
			{
				case Contents.Utf8:
					JsonValidator.ValidateUtf8((byte*)_data, _length, options, ref context, out result);
					break;
				case Contents.Utf16:
					JsonValidator.ValidateUtf16((ushort*)_data, _length, options, ref context, out result);
					break;
				case Contents.Utf8 | Contents.Schema:
					JsonValidator.ValidateSchemaUtf8((byte*)_data, _length, _schema.AsView(), options, ref context, out result);
					break;
				default:
					JsonValidator.ValidateSchemaUtf16((ushort*)_data, _length, _schema.AsView(), options, ref context, out result);
					break;
			}
		}

		[Flags]
		private enum Contents
		{
			Utf8 = 0,
			Utf16 = 1,
			Schema = 2
		}
	}
}
