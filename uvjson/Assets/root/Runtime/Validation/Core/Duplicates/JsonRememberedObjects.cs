using System.Runtime.CompilerServices;
using Unity.Burst.CompilerServices;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Validation.Core.Duplicates
{
	/// <summary>
	/// The keys of earlier objects, as positions in the input, found by the first key. An object that no schema describes and
	/// whose keys are, one by one, those of an earlier object has no duplicates either, so none of them needs hashing.
	/// </summary>
	/// <remarks>
	/// <para>One object per slot: the last one that had to be checked. The keys of an object are only added after those of the
	/// others, never replaced, because an open object may still be compared with them. Once there is no room, no further
	/// object is remembered.</para>
	/// <para>An object that turns out different costs more than one that was never compared, so a slot is given up when most of
	/// its objects do (<see cref="Remember"/>).</para>
	/// </remarks>
	internal unsafe struct JsonRememberedObjects
	{
		/// <summary>Objects with more keys aren't remembered.</summary>
		internal const int MostKeys = 128;

		private const int SlotCount = 256;
		private const int SlotShift = 64 - 8;

		// A slot is judged after this many different objects, and given up if they are over 3 in 4 of its latest ones
		private const int DifferentBeforeGivingUp = 6;
		private const byte GivenUp = byte.MaxValue;

		private struct Slot
		{
			// Where the object is in _keys, or 0
			public ushort Object;

			// How many began with this key, and how many of them were different
			public byte Objects;
			public byte Different;
		}

		private Slot* _slots;

		// For each object the number of its keys, then their positions. The first one has none
		private int* _keys;
		private int _capacity;

		// 0: nothing was looked for in this input, and the slots may be those of another
		private int _count;

		private static int KeyCapacity(int seenCapacity) => (int)math.min(seenCapacity * 2L, ushort.MaxValue) + 1;

		/// <summary>Bytes needed for a <see cref="JsonSeenSet"/> of a capacity.</summary>
		public static long BytesFor(int seenCapacity)
		{
			return SlotCount * (long)sizeof(Slot) + KeyCapacity(seenCapacity) * (long)sizeof(int);
		}

		/// <param name="memory"><see cref="BytesFor"/> bytes, aligned to 4.</param>
		/// <param name="seenCapacity">Capacity of the set.</param>
		public JsonRememberedObjects(byte* memory, int seenCapacity)
		{
			_slots = (Slot*)memory;
			_keys = (int*)(_slots + SlotCount);
			_capacity = KeyCapacity(seenCapacity);
			_count = 0;
			_keys[0] = 0;
		}

		/// <summary>Has to be called before each input: the positions are only good for one.</summary>
		public void Forget()
		{
			_count = 0;
			_keys[0] = 0;
		}

		/// <summary>The slot of objects whose first key starts with these (up to 8) units.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int SlotOf(ulong firstKey) => (int)((firstKey * 0x9E37_79B9_7F4A_7C15ul) >> SlotShift);

		/// <summary>An object of the slot for <see cref="KeysOf"/>, which has no keys if none is remembered.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int Find(int slot)
		{
			if (Hint.Unlikely(_count == 0))
				ClearSlots();

			if (Hint.Unlikely(_slots[slot].Objects == byte.MaxValue))
				Age(slot);

			_slots[slot].Objects++;
			return _slots[slot].Object;
		}

		/// <summary>The number of the object's keys, then the position of each one's opening quote.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int* KeysOf(int index) => _keys + index;

		/// <summary>
		/// An object that was different from the slot's, or the first: takes its place, unless the slot is given up.
		/// </summary>
		/// <param name="slot">Its slot.</param>
		/// <param name="positions">The opening quotes of all of its keys, which are distinct.</param>
		/// <param name="count">Number of keys.</param>
		public void Remember(int slot, int* positions, int count)
		{
			var entry = _slots + slot;

			// Its first key was too close to the end of the input to look for another object
			if (_count == 0 || entry->Different == GivenUp)
				return;

			entry->Different++;

			if (entry->Different >= DifferentBeforeGivingUp && entry->Different * 4 > entry->Objects * 3)
			{
				entry->Different = GivenUp;
				entry->Object = 0;
				return;
			}

			if (count > MostKeys || count >= _capacity - _count)
				return;

			_keys[_count] = count;
			UnsafeUtility.MemCpy(_keys + _count + 1, positions, count * (long)sizeof(int));
			entry->Object = (ushort)_count;
			_count += count + 1;
		}

		// Halves the counts, so that they fit and the latest objects count most
		[MethodImpl(MethodImplOptions.NoInlining)]
		private void Age(int slot)
		{
			_slots[slot].Objects >>= 1;

			if (_slots[slot].Different != GivenUp)
				_slots[slot].Different >>= 1;
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private void ClearSlots()
		{
			UnsafeUtility.MemClear(_slots, SlotCount * (long)sizeof(Slot));
			_count = 1;
		}
	}
}
