using System;
using System.Runtime.InteropServices;

namespace Saesentsessis.Json.Schema.Runtime
{
	[StructLayout(LayoutKind.Sequential)]
	public readonly struct RuntimeJsonSchemaProperty : IEquatable<RuntimeJsonSchemaProperty>, IEquatable<int>
	{
		private readonly int _keyHash;
		private readonly int _nodeIndex;

		public RuntimeJsonSchemaProperty(int keyHash, int nodeIndex)
		{
			_keyHash = keyHash;
			_nodeIndex = nodeIndex;
		}
		
		public int NodeIndex => _nodeIndex;

		public bool Equals(RuntimeJsonSchemaProperty other)
		{
			return _keyHash == other._keyHash && _nodeIndex == other._nodeIndex;
		}

		public bool Equals(int other)
		{
			return _keyHash == other;
		}

		public override bool Equals(object obj)
		{
			return obj switch
			{
				RuntimeJsonSchemaProperty schema => Equals(schema),
				int hash => Equals(hash),
				_ => false
			};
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
			return !left.Equals(right);
		}
	}
}