using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Json.Schema.Compiler
{
	/// <summary>
	/// The names in the <c>#anchor</c>s and <c>#ref</c>s of one file, by their text, and what each one stands for.
	/// </summary>
	internal unsafe struct SchemaNameTable : IDisposable
	{
		private SchemaKeyTable _names;
		private UnsafeList<Entry> _entries;

		public SchemaNameTable(int capacity, Allocator allocator)
		{
			_names = new SchemaKeyTable(capacity, allocator);
			_entries = new UnsafeList<Entry>(capacity, allocator);
		}

		/// <summary>The index of a name. A new one stands for nothing yet.</summary>
		/// <param name="block">The text of all names, which has to be the same list every time.</param>
		public int GetOrAdd(ref NativeList<byte> block, byte* text, int length)
		{
			var name = _names.GetOrAdd(ref block, text, length);

			if (name == _entries.Length)
				_entries.Add(new Entry { NodeIndex = NativeJsonSchema.InvalidNodeIndex });

			return name;
		}

		/// <inheritdoc cref="GetOrAdd(ref NativeList{byte}, byte*, int)"/>
		public int GetOrAdd(ref NativeList<byte> block, ReadOnlySpan<byte> text)
		{
			fixed (byte* textPtr = text)
				return GetOrAdd(ref block, textPtr, text.Length);
		}

		/// <summary>A node, a local id while the anchor's own text is being compiled, or
		/// <see cref="NativeJsonSchema.InvalidNodeIndex"/> without an anchor.</summary>
		public ref int NodeOf(int name) => ref _entries.Ptr[name].NodeIndex;

		/// <summary>Where the name is in the last reference that came before its anchor.</summary>
		public ref int ReferenceStartOf(int name) => ref _entries.Ptr[name].ReferenceStart;

		public int LengthOf(int name) => _names[name].KeyLength;

		/// <summary>For the next file. The block has to be cleared too.</summary>
		public void Clear()
		{
			_names.Clear();
			_entries.Clear();
		}

		public void Dispose()
		{
			_names.Dispose();
			_entries.Dispose();
		}

		private struct Entry
		{
			public int NodeIndex;
			public int ReferenceStart;
		}
	}
}
