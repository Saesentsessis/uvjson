using System;
using System.Runtime.InteropServices;

namespace Saesentsessis.Json.Schema
{
	/// <summary>
	/// One declared key of a schema object: the node its value must match, and its text in the schema's key block
	/// (<see cref="NativeJsonSchema.Keys"/>).
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Size = 16)]
	public readonly struct RuntimeJsonSchemaProperty : IEquatable<RuntimeJsonSchemaProperty>
	{
		// Set in _keyLength for a key whose text can't be compared with the input as it is
		private const int NotPlain = 1 << 31;

		private readonly int _keyHash;
		private readonly int _nodeIndex;
		private readonly int _keyOffset;
		private readonly int _keyLength;

		/// <param name="isPlain"><see cref="SchemaKeyTable.IsPlain"/> of the key's text.</param>
		internal RuntimeJsonSchemaProperty(int keyHash, int nodeIndex, int keyOffset, int keyLength, bool isPlain)
			: this(keyHash, nodeIndex, keyOffset, isPlain ? keyLength : keyLength | NotPlain)
		{
		}

		private RuntimeJsonSchemaProperty(int keyHash, int nodeIndex, int keyOffset, int keyLength)
		{
			_keyHash = keyHash;
			_nodeIndex = nodeIndex;
			_keyOffset = keyOffset;
			_keyLength = keyLength;
		}

		/// <summary>FNV-1a of the key's UTF-8 text. Only a filter: different keys can share it.</summary>
		public int KeyHash => _keyHash;

		public int NodeIndex => SchemaAnyIndex.Unmarked(_nodeIndex);

		/// <summary><see cref="NodeIndex"/>, or negative in a loaded schema if any value will do (<see cref="SchemaAnyIndex"/>).</summary>
		internal int NodeToCheck => _nodeIndex;

		/// <summary>
		/// Offset of the key's text in the key block. A key that is part of another one has its text inside it, so different
		/// keys can have the same offset. Only while a schema is being compiled do equal offsets mean equal keys.
		/// </summary>
		public int KeyOffset => _keyOffset;

		/// <summary>Length of the key's text in bytes.</summary>
		public int KeyLength => _keyLength & ~NotPlain;

		/// <summary>
		/// <see cref="KeyLength"/> of a plain key (<see cref="SchemaKeyTable.IsPlain"/>), which has as many code units in the
		/// input. Negative for any other key, so that comparing the input with its text never matches.
		/// </summary>
		internal int PlainKeyLength => _keyLength;

		/// <summary>The same key with another node.</summary>
		internal RuntimeJsonSchemaProperty WithNodeIndex(int nodeIndex)
		{
			return new RuntimeJsonSchemaProperty(_keyHash, nodeIndex, _keyOffset, _keyLength);
		}

		/// <summary>The same key after its text has moved.</summary>
		internal RuntimeJsonSchemaProperty WithKeyOffset(int keyOffset)
		{
			return new RuntimeJsonSchemaProperty(_keyHash, _nodeIndex, keyOffset, _keyLength);
		}

		public bool Equals(RuntimeJsonSchemaProperty other)
		{
			return _keyHash == other._keyHash && _nodeIndex == other._nodeIndex && _keyOffset == other._keyOffset &&
			       _keyLength == other._keyLength;
		}

		public override bool Equals(object obj)
		{
			return obj is RuntimeJsonSchemaProperty other && Equals(other);
		}

		public override int GetHashCode()
		{
			return _keyHash;
		}

		public static bool operator ==(RuntimeJsonSchemaProperty left, RuntimeJsonSchemaProperty right)
		{
			return left.Equals(right);
		}

		public static bool operator !=(RuntimeJsonSchemaProperty left, RuntimeJsonSchemaProperty right)
		{
			return left.Equals(right) == false;
		}
	}
}
