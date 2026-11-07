using System;

namespace Saesentsessis.Json.Schema.Runtime
{
	// ReSharper disable once InconsistentNaming
	public struct FNV1aHash : IEquatable<FNV1aHash>
	{
		private const ulong HashSeed = 14695981039346656037UL;
		
		private ulong _value;

		public FNV1aHash(ulong seed)
		{
			_value = seed;
		}
		
		public static FNV1aHash Default => new(HashSeed);
		
		public FNV1aHash Combine(int value)
		{
			_value ^= unchecked((uint)value);
			_value *= 1099511628211UL;
			return this;
		}

		public FNV1aHash Combine(long value)
		{
			_value ^= unchecked((ulong)value);
			_value *= 1099511628211UL;
			return this;
		}
		
		public bool Equals(FNV1aHash other)
		{
			return _value == other._value;
		}

		public override bool Equals(object obj)
		{
			return obj is FNV1aHash other && Equals(other);
		}

		public override int GetHashCode()
		{
			return _value.GetHashCode();
		}

		public static bool operator ==(FNV1aHash left, FNV1aHash right)
		{
			return left.Equals(right);
		}

		public static bool operator !=(FNV1aHash left, FNV1aHash right)
		{
			return !left.Equals(right);
		}
	}
}