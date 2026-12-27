using System;
using System.Buffers;
using System.Runtime.InteropServices;

namespace Saesentsessis.Json.Schema.Jobs
{
	/// <summary>A managed text that the garbage collector doesn't move or collect until <see cref="Release"/>, on any thread.</summary>
	internal readonly unsafe struct PinnedText
	{
		/// <summary>The first unit, or null if the text is empty.</summary>
		public readonly void* Data;

		/// <summary>In code units.</summary>
		public readonly int Length;
		public readonly bool IsUtf16;

		// Of the array or string, or of a boxed MemoryHandle
		private readonly GCHandle _handle;

		public PinnedText(byte[] utf8) : this(utf8, 0, utf8?.Length ?? 0, false)
		{
		}

		public PinnedText(string utf16) : this(utf16, 0, utf16?.Length ?? 0, true)
		{
		}

		private PinnedText(object text, int start, int length, bool isUtf16)
		{
			this = default;
			Length = length;
			IsUtf16 = isUtf16;

			// Empty text has no first unit to point at
			if (length == 0)
				return;

			_handle = GCHandle.Alloc(text, GCHandleType.Pinned);
			Data = (byte*)_handle.AddrOfPinnedObject() + (isUtf16 ? start * (long)sizeof(char) : start);
		}

		// Memory of a MemoryManager: it knows how to pin it. Boxed, because a job can't have a MemoryHandle as a field
		private PinnedText(MemoryHandle memory, int length, bool isUtf16)
		{
			Data = memory.Pointer;
			Length = length;
			IsUtf16 = isUtf16;
			_handle = GCHandle.Alloc(memory);
		}

		public bool IsPinned => _handle.IsAllocated;

		public static PinnedText From(ReadOnlyMemory<byte> utf8)
		{
			if (utf8.IsEmpty)
				return default;

			if (MemoryMarshal.TryGetArray(utf8, out var part))
				return new PinnedText(part.Array, part.Offset, part.Count, false);

			return new PinnedText(utf8.Pin(), utf8.Length, false);
		}

		public static PinnedText From(ReadOnlyMemory<char> utf16)
		{
			if (utf16.IsEmpty)
				return new PinnedText(string.Empty);

			if (MemoryMarshal.TryGetString(utf16, out var text, out var start, out var length))
				return new PinnedText(text, start, length, true);

			if (MemoryMarshal.TryGetArray(utf16, out var part))
				return new PinnedText(part.Array, part.Offset, part.Count, true);

			return new PinnedText(utf16.Pin(), utf16.Length, true);
		}

		public void Release()
		{
			if (_handle.IsAllocated == false)
				return;

			if (_handle.Target is MemoryHandle memory)
				memory.Dispose();

			_handle.Free();
		}
	}
}
