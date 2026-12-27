using System;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Compiler
{
	/// <summary>
	/// Finds things kept in a list by their hash, whose top bits have to be good. It holds hashes and indices only, so the caller compares the things:
	/// <code>
	/// for (var slot = table.Start(hash); table.MoveNext(ref slot, hash, out var index);)
	///     if (list[index] == thing) return index;
	/// </code>
	/// </summary>
	internal unsafe struct SchemaIndexTable : IDisposable
	{
		// The hash in the high half, and the index plus one in the low one. 0 is free
		private UnsafeList<ulong> _slots;
		private int _count;

		// Leaves as many of a hash's top bits as there are slots for. The lower ones of a product don't depend on all of its factors
		private int _shift;

		public SchemaIndexTable(int capacity, Allocator allocator)
		{
			_slots = CreateSlots(math.ceilpow2(math.max(capacity, 8) * 2), allocator);
			_shift = math.lzcnt(_slots.Length) + 1;
			_count = 0;
		}

		public void Clear()
		{
			_count = 0;
			UnsafeUtility.MemClear(_slots.Ptr, (long)_slots.Length * sizeof(ulong));
		}

		public void Dispose() => _slots.Dispose();

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int Start(uint hash) => (int)(hash >> _shift) - 1;

		/// <summary>The next index added with <paramref name="hash"/>. False after the last one.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool MoveNext(ref int slot, uint hash, out int index)
		{
			while (true)
			{
				slot = (slot + 1) & (_slots.Length - 1);
				var entry = _slots.Ptr[slot];
				index = (int)(uint)entry - 1;

				if (entry == 0)
					return false;

				if ((uint)(entry >> 32) == hash)
					return true;
			}
		}

		public void Add(uint hash, int index)
		{
			// At most half full, so there is always a free slot near
			if (++_count * 2 > _slots.Length)
				Grow();

			Insert(ref _slots, _shift, (ulong)hash << 32 | (uint)(index + 1));
		}

		private void Grow()
		{
			var slots = CreateSlots(_slots.Length * 4, _slots.Allocator.ToAllocator);
			_shift -= 2;

			foreach (var entry in _slots)
			{
				if (entry != 0)
					Insert(ref slots, _shift, entry);
			}

			_slots.Dispose();
			_slots = slots;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static void Insert(ref UnsafeList<ulong> slots, int shift, ulong entry)
		{
			var slot = (int)((uint)(entry >> 32) >> shift);

			while (slots.Ptr[slot] != 0)
				slot = (slot + 1) & (slots.Length - 1);

			slots.Ptr[slot] = entry;
		}

		private static UnsafeList<ulong> CreateSlots(int length, Allocator allocator)
		{
			var slots = new UnsafeList<ulong>(length, allocator) { Length = length };
			UnsafeUtility.MemClear(slots.Ptr, (long)length * sizeof(ulong));
			return slots;
		}
	}
}
