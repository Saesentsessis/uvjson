using System;
using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Utils;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Json.Schema.Compiler
{
	/// <summary>
	/// Builds a schema's key block: the UTF-8 text of its keys, back to back, each distinct key once. Equal keys get
	/// equal offsets and different keys never do, whatever their hashes. <see cref="SchemaTextCompactor"/> ends that.
	/// </summary>
	internal unsafe struct SchemaKeyTable : IDisposable
	{
		// One per key, without a node
		private UnsafeList<RuntimeJsonSchemaProperty> _keys;
		private SchemaIndexTable _indices;

		public SchemaKeyTable(int capacity, Allocator allocator)
		{
			_keys = new UnsafeList<RuntimeJsonSchemaProperty>(capacity, allocator);
			_indices = new SchemaIndexTable(capacity, allocator);
		}

		/// <summary>How many different keys there are.</summary>
		public int Count => _keys.Length;

		/// <summary>A property with the key, but without a node.</summary>
		public RuntimeJsonSchemaProperty this[int key] => _keys.Ptr[key];

		/// <summary>The block has to be cleared too.</summary>
		public void Clear()
		{
			_keys.Clear();
			_indices.Clear();
		}

		public void Dispose()
		{
			_keys.Dispose();
			_indices.Dispose();
		}

		/// <summary>The index of the key <paramref name="text"/> (UTF-8, without escapes). A new one is added, and its text to
		/// <paramref name="block"/>, which has to be the same list every time.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int GetOrAdd(ref NativeList<byte> block, byte* text, int length)
		{
			var hash = Hash(text, length);
			var blockPtr = (byte*)block.GetUnsafeReadOnlyPtr();

			for (var slot = _indices.Start(hash); _indices.MoveNext(ref slot, hash, out var index);)
			{
				if (_keys.Ptr[index].KeyLength == length && AreEqual(blockPtr + _keys.Ptr[index].KeyOffset, text, length))
					return index;
			}

			return Add(ref block, text, length, hash);
		}

		/// <summary>A property with the key <paramref name="text"/>.</summary>
		public RuntimeJsonSchemaProperty CreateProperty(ref NativeList<byte> block, ReadOnlySpan<byte> text, int nodeIndex)
		{
			fixed (byte* textPtr = text)
				return this[GetOrAdd(ref block, textPtr, text.Length)].WithNodeIndex(nodeIndex);
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private int Add(ref NativeList<byte> block, byte* text, int length, uint hash)
		{
			var index = _keys.Length;
			var offset = block.Length;

			block.AddRange(text, length);

			// The empty key takes a byte too, or the next key would share its offset
			if (length == 0)
				block.Add(0);

			_indices.Add(hash, index);
			_keys.Add(new RuntimeJsonSchemaProperty(StringUtils.CalculateFNV1aHash(new ReadOnlySpan<byte>(text, length)),
				NativeJsonSchema.InvalidNodeIndex, offset, length, IsPlain(text, length)));

			return index;
		}

		/// <summary>
		/// The key can be in a document exactly as it is here, in both encodings: ASCII, not empty, and nothing that JSON
		/// escapes. Any other key is only matched decoded (<see cref="Validation.Core.JsonKeyReader{TUnits}"/>).
		/// </summary>
		public static bool IsPlain(byte* text, int length)
		{
			for (var i = 0; i < length; i++)
			{
				if (text[i] < 0x20 || text[i] >= 0x80 || text[i] == '"' || text[i] == '\\')
					return false;
			}

			return length > 0;
		}

		// Not the hash in the properties (FNV-1a), which takes a multiplication per byte, one after the other
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static uint Hash(byte* text, int length)
		{
			const ulong first = 0x9E37_79B9_7F4A_7C15ul;
			const ulong second = 0xD6E8_FEB8_6659_FD93ul;

			var hash = (ulong)length * second;

			for (; length > 16; length -= 8, text += 8)
				hash = (hash ^ *(ulong*)text) * first ^ hash >> 29;

			ReadEnds(text, length, out var start, out var end);

			hash = (hash ^ start) * first;
			hash = (hash ^ hash >> 32 ^ end) * second;
			return (uint)(hash >> 32);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool AreEqual(byte* a, byte* b, int length)
		{
			if (length > 16)
				return UnsafeUtility.MemCmp(a, b, length) == 0;

			ReadEnds(a, length, out var aStart, out var aEnd);
			ReadEnds(b, length, out var bStart, out var bEnd);
			return ((aStart ^ bStart) | (aEnd ^ bEnd)) == 0;
		}

		// All of up to 16 bytes, some of them twice, and nothing past them
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static void ReadEnds(byte* text, int length, out ulong start, out ulong end)
		{
			end = 0;

			if (length >= 8)
			{
				start = *(ulong*)text;
				end = *(ulong*)(text + length - 8);
			}
			else if (length >= 4)
			{
				start = *(uint*)text | (ulong)*(uint*)(text + length - 4) << 32;
			}
			else
			{
				start = length > 0 ? text[0] | (ulong)text[length >> 1] << 8 | (ulong)text[length - 1] << 16 : 0ul;
			}
		}
	}
}
