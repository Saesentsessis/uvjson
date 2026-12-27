using System;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Json.Schema.Compiler
{
	/// <summary>What the schema compiler looks up for each value: the keys, names and nodes there are already.</summary>
	internal unsafe struct SchemaCompilerTables : IDisposable
	{
		public SchemaKeyTable Keys;

		/// <summary>Of the file being compiled.</summary>
		public SchemaNameTable Names;

		/// <summary>Of all files, because objects are compared with the ids in them.</summary>
		public UnsafeList<SchemaLocalId> LocalIds;

		private SchemaIndexTable _nodes;

		// Of each key, the object being compiled that has it (or the innermost one of them)
		private UnsafeList<int> _keyOwners;
		private int _lastObject;

		public SchemaCompilerTables(int keyCapacity, int nodeCapacity, Allocator allocator)
		{
			Keys = new SchemaKeyTable(keyCapacity, allocator);
			Names = new SchemaNameTable(8, allocator);
			LocalIds = new UnsafeList<SchemaLocalId>(8, allocator);
			_nodes = new SchemaIndexTable(nodeCapacity, allocator);
			_keyOwners = new UnsafeList<int>(keyCapacity, allocator);
			_lastObject = 0;
		}

		public void Dispose()
		{
			Keys.Dispose();
			Names.Dispose();
			LocalIds.Dispose();
			_nodes.Dispose();
			_keyOwners.Dispose();
		}

		/// <summary>A new local id.</summary>
		public int AddLocalId(int target, int name)
		{
			LocalIds.Add(new SchemaLocalId { Target = target, Name = name, Resolved = NativeJsonSchema.InvalidNodeIndex });
			return -LocalIds.Length;
		}

		/// <summary>An id for the next object, which no other has.</summary>
		public int NextObject() => ++_lastObject;

		/// <summary>Gives a key to an object. The owner before that has to get it back when the object ends. If it is the same
		/// object, the key is there twice.</summary>
		public int SetKeyOwner(int key, int objectId)
		{
			if (key >= _keyOwners.Length)
				_keyOwners.Resize(Keys.Count, NativeArrayOptions.ClearMemory);

			var previous = _keyOwners.Ptr[key];
			_keyOwners.Ptr[key] = objectId;
			return previous;
		}

		/// <summary>The index of an equal node, which is added if there is none.</summary>
		public int GetOrAddNode(ref NativeList<RuntimeJsonSchemaNode> nodes, RuntimeJsonSchemaNode node)
		{
			// The parts of a node that its type doesn't use are zeros
			var words = (ulong*)&node;
			var hash = Hash(words);
			var nodesPtr = (ulong*)nodes.GetUnsafeReadOnlyPtr();

			for (var slot = _nodes.Start(hash); _nodes.MoveNext(ref slot, hash, out var index);)
			{
				var other = nodesPtr + index * 3L;

				if (((words[0] ^ other[0]) | (words[1] ^ other[1]) | (words[2] ^ other[2])) == 0)
					return index;
			}

			nodes.Add(node);
			_nodes.Add(hash, nodes.Length - 1);
			return nodes.Length - 1;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static uint Hash(ulong* node)
		{
			var hash = node[0] * 0x9E37_79B9_7F4A_7C15ul;
			hash = (hash ^ hash >> 32 ^ node[1]) * 0xD6E8_FEB8_6659_FD93ul;
			hash = (hash ^ hash >> 32 ^ node[2]) * 0x9E37_79B9_7F4A_7C15ul;
			return (uint)(hash >> 32);
		}
	}
}
