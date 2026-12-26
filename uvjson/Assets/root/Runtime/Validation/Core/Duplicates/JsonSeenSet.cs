using System.Runtime.CompilerServices;
using Unity.Burst.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Validation.Core.Duplicates
{
	/// <summary>
	/// What the open containers have had so far: the undeclared keys of objects and the elements of <c>#unique</c> arrays,
	/// each as a 64-bit value and where it is in the input. In the context's memory, with a fixed capacity.
	/// </summary>
	/// <remarks>
	/// <para>A container that needs it opens a scope, at its first value, and closes it at its end. Scopes nest like the
	/// containers, so the entries are a stack.</para>
	/// <para>A value is compared with the others of a small scope directly, by their tags first (<see cref="JsonSeenTags"/>). A scope of more than
	/// <see cref="ValuesToCompare"/> has all of its entries in a hash table as well, which every scope shares. Entries leave
	/// it in the reverse order they came in, so with linear probing a removed one never breaks another's chain.</para>
	/// </remarks>
	internal unsafe struct JsonSeenSet
	{
		/// <summary>Up to this many values in a scope, a new one is compared with each.</summary>
		internal const int ValuesToCompare = JsonSeenTags.WindowTags;

		private ulong* _values;
		private int* _positions;

		// Of the values in scopes that are compared directly
		private ushort* _tags;

		// Entry index + 1, or 0
		private int* _slots;
		private int _capacity;
		private int _slotShift;
		private int _count;

		// The first entry of the open scope. The one before it is no value: its position is the scope around this one
		private int _scope;
		private int _usedSlots;
		private bool _areSlotsClear;

		/// <summary>Where the element of a <c>#unique</c> array being validated starts. The set only keeps it.</summary>
		public int ElementStart;

		/// <summary>Earlier objects that the keys of new ones are compared with first. Not part of the set.</summary>
		public JsonRememberedObjects Remembered;

		public int Capacity => _capacity;

		/// <param name="capacity">Values and open scopes together, or 0.</param>
		/// <param name="allocator">Allocator of the set, all in one block.</param>
		public static JsonSeenSet* Create(int capacity, Allocator allocator)
		{
			// At most half full. The slots are cleared by the first scope that needs them
			var slots = capacity > ValuesToCompare ? math.ceilpow2(capacity * 2) : 0;
			// As many as are compared can be read from the start of a scope, whatever its size
			var tags = capacity + ValuesToCompare;
			var bytes = sizeof(JsonSeenSet) + capacity * (long)sizeof(ulong) + (capacity + slots) * (long)sizeof(int) +
			            JsonRememberedObjects.BytesFor(capacity) + tags * (long)sizeof(ushort);
			var set = (JsonSeenSet*)UnsafeUtility.Malloc(bytes, UnsafeUtility.AlignOf<ulong>(), allocator);

			*set = default;
			set->_values = (ulong*)(set + 1);
			set->_positions = (int*)(set->_values + capacity);
			set->_slots = set->_positions + capacity;
			set->_capacity = capacity;
			set->Remembered = new JsonRememberedObjects((byte*)(set->_slots + slots), capacity);
			set->_tags = (ushort*)((byte*)(set->_slots + slots) + JsonRememberedObjects.BytesFor(capacity));
			set->_slotShift = 64 - math.tzcnt(math.max(slots, 2));

			return set;
		}

		/// <summary>Empties the set after an input that failed. A valid one closes all of its scopes.</summary>
		public void Clear()
		{
			_areSlotsClear &= _usedSlots == 0;
			_usedSlots = 0;
			_count = 0;
			_scope = 0;
		}

		public bool TryOpenScope()
		{
			if (_count == _capacity)
				return false;

			_values[_count] = 0;
			_positions[_count] = _scope;
			_count++;
			_scope = _count;
			return true;
		}

		public void CloseScope()
		{
			if (_count - _scope > ValuesToCompare)
			{
				for (var entry = _count - 1; entry >= _scope; entry--)
				{
					var slot = SlotOf(_values[entry]);

					while (_slots[slot] != entry + 1)
						slot = NextSlot(slot);

					_slots[slot] = 0;
				}

				_usedSlots -= _count - _scope;
			}

			_count = _scope - 1;
			_scope = _positions[_count];
		}

		/// <summary>
		/// The next entry of the open scope with this value, or -1. <paramref name="cursor"/> starts as -1 and is only passed
		/// back, to go on after an entry.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int Find(ulong value, ref int cursor)
		{
			return _count - _scope > ValuesToCompare ? FindSlot(value, ref cursor) : FindEntry(value, ref cursor);
		}

		private int FindEntry(ulong value, ref int cursor)
		{
			var values = _values + _scope;
			var count = _count - _scope;

			if (cursor < 0 && JsonSeenTags.IsAny(JsonSeenTags.Of(value), _tags + _scope, count) == false)
				return -1;

			for (var i = cursor + 1; i < count; i++)
			{
				if (values[i] != value)
					continue;

				cursor = i;
				return _scope + i;
			}

			return -1;
		}

		private int FindSlot(ulong value, ref int cursor)
		{
			for (var slot = cursor < 0 ? SlotOf(value) : NextSlot(cursor); _slots[slot] != 0; slot = NextSlot(slot))
			{
				var entry = _slots[slot] - 1;

				if (entry < _scope || _values[entry] != value)
					continue;

				cursor = slot;
				return entry;
			}

			return -1;
		}

		public int PositionOf(int entry) => _positions[entry];

		/// <summary>False if the set is full.</summary>
		public bool TryAdd(ulong value, int position)
		{
			if (_count == _capacity)
				return false;

			_values[_count] = value;
			_positions[_count] = position;
			_count++;

			var inScope = _count - _scope;

			if (inScope > ValuesToCompare + 1)
				AddSlot(_count - 1);
			else if (inScope == ValuesToCompare + 1)
				AddScopeSlots();
			else
				_tags[_count - 1] = JsonSeenTags.Of(value);

			return true;
		}

		/// <summary>
		/// Adds a value that the open scope doesn't have. False, with nothing changed, if it might have it, if the set is full
		/// and when the scope becomes too large to compare with each value: <see cref="Find"/> and <see cref="TryAdd"/> tell.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool TryAddNew(ulong value, int position)
		{
			var count = _count;
			var inScope = count - _scope;

			if (Hint.Unlikely(count == _capacity | inScope == ValuesToCompare))
				return false;

			if (inScope < ValuesToCompare)
			{
				var tag = JsonSeenTags.Of(value);

				if (Hint.Unlikely(JsonSeenTags.IsAny(tag, _tags + _scope, inScope)))
					return false;

				_tags[count] = tag;
			}
			else
			{
				var slot = SlotOf(value);

				for (; _slots[slot] != 0; slot = NextSlot(slot))
				{
					if (Hint.Unlikely(_values[_slots[slot] - 1] == value))
						return false;
				}

				_slots[slot] = count + 1;
				_usedSlots++;
			}

			_values[count] = value;
			_positions[count] = position;
			_count = count + 1;
			return true;
		}

		/// <summary>Remembers the object whose scope is open and about to be closed.</summary>
		public void RememberObject(int slot) => Remembered.Remember(slot, _positions + _scope, _count - _scope);

		// The open scope has become too large to compare with each value
		[MethodImpl(MethodImplOptions.NoInlining)]
		private void AddScopeSlots()
		{
			if (_areSlotsClear == false)
			{
				UnsafeUtility.MemClear(_slots, (1L << (64 - _slotShift)) * sizeof(int));
				_areSlotsClear = true;
			}

			for (var entry = _scope; entry < _count; entry++)
				AddSlot(entry);
		}

		private void AddSlot(int entry)
		{
			var slot = SlotOf(_values[entry]);

			while (_slots[slot] != 0)
				slot = NextSlot(slot);

			_slots[slot] = entry + 1;
			_usedSlots++;
		}

		// The scope is part of it, or keys that every nested object has would all share a chain
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private int SlotOf(ulong value)
		{
			return (int)(((value ^ (ulong)(uint)_scope << 32) * 0x9E37_79B9_7F4A_7C15ul) >> _slotShift);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private int NextSlot(int slot) => (slot + 1) & (int)((1u << (64 - _slotShift)) - 1);
	}
}
