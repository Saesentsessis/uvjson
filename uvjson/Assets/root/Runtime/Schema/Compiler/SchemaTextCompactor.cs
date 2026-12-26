using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Compiler
{
	/// <summary>
	/// Lets names share their text: "Style" is the end of "UseStyle", and "UseStyle" and "StyleName" overlap in
	/// "UseStyleName". The last step of building an asset, because until then the compilers take equal offsets for equal keys
	/// (<see cref="SchemaKeyTable"/>), and afterwards "Use" and "UseStyle" have the same offset too.
	/// </summary>
	/// <remarks>
	/// An Aho-Corasick automaton of all names: a state is a start of some name, and its link leads to the longest other state
	/// that it ends with. A name that a link leads to is inside another one. The others are joined at their longest overlaps
	/// first, by following the links from the ends of the names (Ukkonen, 1990). That isn't always the shortest text (finding
	/// it takes exponential time), but takes time proportional to the text only.
	/// </remarks>
	[BurstCompile]
	internal static unsafe class SchemaTextCompactor
	{
		private const int None = -1;

		/// <summary>The key block with shared text. Moves the offsets of <paramref name="properties"/>.</summary>
		public static NativeArray<byte> CompactKeys(NativeArray<RuntimeJsonSchemaProperty> properties, in NativeArray<byte> keys,
			Allocator allocator)
		{
			var text = new UnsafeList<byte>(keys.Length, Allocator.TempJob);

			CompactKeys((RuntimeJsonSchemaProperty*)properties.GetUnsafePtr(), properties.Length,
				(byte*)keys.GetUnsafeReadOnlyPtr(), keys.Length, ref text);

			var result = new NativeArray<byte>(text.Length, allocator, NativeArrayOptions.UninitializedMemory);
			UnsafeUtility.MemCpy(result.GetUnsafePtr(), text.Ptr, text.Length);
			text.Dispose();

			return result;
		}

		[BurstCompile(DisableSafetyChecks = true)]
		private static void CompactKeys([NoAlias] RuntimeJsonSchemaProperty* properties, int propertyCount,
			[NoAlias] byte* keys, int keyByteCount, ref UnsafeList<byte> result)
		{
			var ranges = new UnsafeList<RangeInt>(math.min(propertyCount, keyByteCount) + 1, Allocator.TempJob);

			// The ranges that start at each offset. More than one if the keys come from a compacted schema
			var first = CreateList<int>(keyByteCount + 1, 0xFF);
			var next = new UnsafeList<int>(ranges.Capacity, Allocator.TempJob);

			for (var i = 0; i < propertyCount; i++)
			{
				var range = new RangeInt(properties[i].KeyOffset, properties[i].KeyLength);

				if (Find(in ranges, in first, in next, range) >= 0)
					continue;

				next.Add(first[range.start]);
				first[range.start] = ranges.Length;
				ranges.Add(range);
			}

			var moved = new UnsafeList<RangeInt>(ranges.Length, Allocator.TempJob);
			moved.CopyFrom(ranges);
			Compact(keys, ref moved, ref result);

			for (var i = 0; i < propertyCount; i++)
			{
				var index = Find(in ranges, in first, in next, new RangeInt(properties[i].KeyOffset, properties[i].KeyLength));
				properties[i] = properties[i].WithKeyOffset(moved[index].start);
			}

			moved.Dispose();
			next.Dispose();
			first.Dispose();
			ranges.Dispose();
		}

		private static int Find(in UnsafeList<RangeInt> ranges, in UnsafeList<int> first, in UnsafeList<int> next, RangeInt range)
		{
			var index = first[range.start];

			while (index >= 0 && ranges[index].length != range.length)
				index = next[index];

			return index;
		}

		/// <summary>
		/// Fills <paramref name="result"/> with a text that contains every name, and points <paramref name="ranges"/> to it. The
		/// ranges keep their order and lengths.
		/// </summary>
		[BurstCompile(DisableSafetyChecks = true)]
		public static void Compact([NoAlias] byte* text, ref UnsafeList<RangeInt> ranges, ref UnsafeList<byte> result)
		{
			result.Clear();

			if (ranges.IsEmpty)
				return;

			SortNames(text, in ranges, out var names, out var byteCount);
			var automaton = new Automaton(names.Length, byteCount);

			automaton.Build(names);
			automaton.JoinNames();

			if (result.Capacity < byteCount)
				result.SetCapacity(byteCount);

			// The names that start a chain, in the order of the ranges
			var positions = new UnsafeList<int>(names.Length, Allocator.TempJob) { Length = names.Length };

			for (var i = 0; i < names.Length; i++)
				positions[names[i].Range] = i;

			foreach (var position in positions)
			{
				if (automaton.Joins[position].Host != None || automaton.Joins[position].HasPrevious)
					continue;

				for (var name = position; name != None; name = automaton.Joins[name].Next)
				{
					ref var range = ref ranges.ElementAt(names[name].Range);
					var overlap = automaton.Joins[name].Overlap;

					range.start = result.Length - overlap;
					result.AddRangeNoResize(names[name].Text + overlap, names[name].Length - overlap);
				}
			}

			for (var i = 0; i < names.Length; i++)
			{
				if (automaton.Joins[i].Host == None)
					continue;

				var host = automaton.FollowHosts(i, out var offset);
				ranges.ElementAt(names[i].Range).start = ranges[names[host].Range].start + offset;
			}

			positions.Dispose();
			automaton.Dispose();
			names.Dispose();
		}

		private static void SortNames(byte* text, in UnsafeList<RangeInt> ranges, out UnsafeList<Name> names, out int byteCount)
		{
			names = new UnsafeList<Name>(ranges.Length, Allocator.TempJob);
			byteCount = 0;

			for (var i = 0; i < ranges.Length; i++)
			{
				var name = new Name { Text = text + ranges[i].start, Length = ranges[i].length, Range = i };

				for (var b = 0; b < 8; b++)
					name.Start = name.Start << 8 | (b < name.Length ? name.Text[b] : 0ul);

				names.AddNoResize(name);
				byteCount += name.Length;
			}

			names.Sort(new NameOrder());
		}

		private static UnsafeList<T> CreateList<T>(int length, byte fill) where T : unmanaged
		{
			var list = new UnsafeList<T>(length, Allocator.TempJob) { Length = length };
			UnsafeUtility.MemSet(list.Ptr, fill, (long)length * UnsafeUtility.SizeOf<T>());
			return list;
		}

		private struct Name
		{
			/// <summary>The first 8 bytes, the first one highest, and zeros after the end. Settles most comparisons.</summary>
			public ulong Start;
			public byte* Text;
			public int Length;
			public int Range;
		}

		// By their bytes, the end before any byte
		private struct NameOrder : IComparer<Name>
		{
			public int Compare(Name x, Name y)
			{
				if (x.Start != y.Start)
					return x.Start < y.Start ? -1 : 1;

				var common = math.min(x.Length, y.Length);
				var difference = common > 8 ? UnsafeUtility.MemCmp(x.Text + 8, y.Text + 8, common - 8) : 0;

				if (difference != 0)
					return difference;

				return x.Length != y.Length ? x.Length - y.Length : x.Range - y.Range;
			}
		}

		/// <summary>Where a name goes, by its place in the sorted names.</summary>
		private struct Join
		{
			/// <summary>Another name that contains this one, or none, and where.</summary>
			public int Host;
			public int HostOffset;

			/// <summary>The name that follows in the text, and how many bytes this one shares with the one before it.</summary>
			public int Next;
			public int Overlap;

			public bool HasPrevious => Overlap > 0;
		}

		/// <summary>
		/// The states level by level, so the children of a state follow each other, and those of the next state follow them.
		/// </summary>
		private struct Automaton
		{
			private const int Root = 0;

			private struct State
			{
				/// <summary>The sorted names that start with this state.</summary>
				public int FirstName;
				public int NamesEnd;

				public int FirstChild;

				/// <summary>The longest other state that this one ends with.</summary>
				public int Link;
				public int Length;

				public bool IsEndOf(in Name name) => name.Length == Length;
			}

			public UnsafeList<Join> Joins;

			private UnsafeList<State> _states;
			private UnsafeList<byte> _labels;

			/// <summary>The link of the state at the end of each name.</summary>
			private UnsafeList<int> _endLinks;

			public Automaton(int nameCount, int byteCount)
			{
				Joins = new UnsafeList<Join>(nameCount, Allocator.TempJob);
				_states = new UnsafeList<State>(byteCount + 2, Allocator.TempJob);
				_labels = new UnsafeList<byte>(byteCount + 2, Allocator.TempJob);
				_endLinks = new UnsafeList<int>(nameCount, Allocator.TempJob) { Length = nameCount };

				for (var i = 0; i < nameCount; i++)
					Joins.AddNoResize(new Join { Host = None, Next = None });
			}

			public void Dispose()
			{
				Joins.Dispose();
				_states.Dispose();
				_labels.Dispose();
				_endLinks.Dispose();
			}

			/// <summary>Adds all states and finds the names that others contain.</summary>
			public void Build(in UnsafeList<Name> names)
			{
				var rootChildren = stackalloc int[256];
				UnsafeUtility.MemClear(rootChildren, sizeof(int) * 256);

				_states.AddNoResize(new State { NamesEnd = names.Length, FirstChild = 1 });
				_labels.AddNoResize(0);

				// Children go to the end, so all states of a level come before any of the next one
				for (var index = Root; index < _states.Length; index++)
				{
					var state = _states[index];
					var name = state.FirstName;

					_states.ElementAt(index).FirstChild = _states.Length;

					// The names that end here come first. Equal ones are the first of them, which starts any longer one
					if (state.IsEndOf(names[name]))
					{
						_endLinks[name] = state.Link;

						for (name++; name < state.NamesEnd && state.IsEndOf(names[name]); name++)
							SetHost(name, state.FirstName, 0);

						if (name < state.NamesEnd)
							SetHost(state.FirstName, name, 0);
					}

					while (name < state.NamesEnd)
					{
						var label = names[name].Text[state.Length];
						var child = new State { FirstName = name, Length = state.Length + 1 };

						for (name++; name < state.NamesEnd && names[name].Text[state.Length] == label; name++) { }

						child.NamesEnd = name;

						if (index == Root)
						{
							rootChildren[label] = _states.Length;
						}
						else
						{
							child.Link = FindLink(state.Link, label, rootChildren);

							// Only the longest name that the state ends with: a shorter one is found where that name ends
							var ending = _states[child.Link];

							if (child.Link != Root && ending.IsEndOf(names[ending.FirstName]))
								SetHost(ending.FirstName, child.FirstName, child.Length - ending.Length);
						}

						_states.AddNoResize(child);
						_labels.AddNoResize(label);
					}
				}

				// The end of the last state's children
				_states.AddNoResize(new State { FirstChild = _states.Length });
			}

			/// <summary>Joins the names that no other contains, the longest overlaps first.</summary>
			public void JoinNames()
			{
				var nameCount = Joins.Length;

				// Names that end with a state and have no next name yet: a list per state
				var heads = CreateList<int>(_states.Length, 0xFF);
				var tails = CreateList<int>(_states.Length, 0xFF);
				var following = CreateList<int>(nameCount, 0xFF);

				// From each name, the way to the next one without a name before it
				var free = new UnsafeList<int>(nameCount + 1, Allocator.TempJob);

				// Of the first name of a chain its last one, and the other way round
				var chainEnds = new UnsafeList<int>(nameCount, Allocator.TempJob);

				for (var name = 0; name < nameCount; name++)
				{
					var isStored = Joins[name].Host == None;

					free.AddNoResize(isStored ? name : name + 1);
					chainEnds.AddNoResize(name);

					if (isStored)
						Append(ref heads, ref tails, ref following, _endLinks[name], name, name);
				}

				free.AddNoResize(nameCount);

				for (var index = _states.Length - 2; index > Root; index--)
				{
					var head = heads[index];

					if (head == None)
						continue;

					var state = _states[index];
					var tail = tails[index];

					for (var next = FindFree(ref free, state.FirstName); next < state.NamesEnd && head != None;
					     next = FindFree(ref free, next + 1))
					{
						var name = head;
						var before = None;

						// Not to the start of its own chain
						if (chainEnds[name] == next)
						{
							before = name;
							name = following[name];

							if (name == None)
								continue;
						}

						if (before == None)
							head = following[name];
						else
							following[before] = following[name];

						if (tail == name)
							tail = before;

						Joins.ElementAt(name).Next = next;
						Joins.ElementAt(next).Overlap = state.Length;
						free[next] = next + 1;

						var first = chainEnds[name];
						var last = chainEnds[next];
						chainEnds[first] = last;
						chainEnds[last] = first;
					}

					if (head != None)
						Append(ref heads, ref tails, ref following, state.Link, head, tail);
				}

				heads.Dispose();
				tails.Dispose();
				following.Dispose();
				free.Dispose();
				chainEnds.Dispose();
			}

			private static void Append(ref UnsafeList<int> heads, ref UnsafeList<int> tails, ref UnsafeList<int> following,
				int state, int head, int tail)
			{
				if (heads[state] == None)
					heads[state] = head;
				else
					following[tails[state]] = head;

				tails[state] = tail;
			}

			private static int FindFree(ref UnsafeList<int> free, int name)
			{
				while (free[name] != name)
				{
					free[name] = free[free[name]];
					name = free[name];
				}

				return name;
			}

			/// <summary>To the name in the text that contains this one, which every name on the way then points to.</summary>
			public int FollowHosts(int name, out int offset)
			{
				var last = name;
				offset = 0;

				while (Joins[last].Host != None)
				{
					offset += Joins[last].HostOffset;
					last = Joins[last].Host;
				}

				for (var remaining = offset; name != last;)
				{
					ref var join = ref Joins.ElementAt(name);
					var next = join.Host;

					remaining -= join.HostOffset;
					join.HostOffset += remaining;
					join.Host = last;
					name = next;
				}

				return last;
			}

			private void SetHost(int name, int host, int offset)
			{
				ref var join = ref Joins.ElementAt(name);

				if (join.Host != None)
					return;

				join.Host = host;
				join.HostOffset = offset;
			}

			private int FindLink(int link, byte label, int* rootChildren)
			{
				for (; link != Root; link = _states[link].Link)
				{
					var end = _states[link + 1].FirstChild;

					for (var child = _states[link].FirstChild; child < end; child++)
					{
						if (_labels[child] == label)
							return child;
					}
				}

				return rootChildren[label];
			}
		}
	}
}
