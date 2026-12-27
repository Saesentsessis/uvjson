using System;
using System.Runtime.InteropServices;
using Saesentsessis.Json.Schema.Utils;

namespace Saesentsessis.Json.Schema
{
	[StructLayout(LayoutKind.Explicit, Size = 24, Pack = 8)]
	public readonly struct RuntimeJsonSchemaNode : IEquatable<RuntimeJsonSchemaNode>
	{
		// In _numberOptions, instead of WholeNumber: only the numbers that aren't long have to look at it
		private const byte Unsigned = 1 << 3;

		[FieldOffset(0)] public readonly JsonSchemaType Type;

		/// <summary>Null is accepted too: <c>#nullable</c>. Not set for <see cref="JsonSchemaType.Any"/>, which accepts it anyway.</summary>
		[FieldOffset(3)] public readonly bool IsNullable;
		
		// Object fields
		[FieldOffset(2)] public readonly bool AllowAdditionalProperties;
		[FieldOffset(4)] public readonly int PropertiesStartIndex;
		[FieldOffset(8)] public readonly int RequiredPropertiesCount;
		[FieldOffset(12)] public readonly int OptionalPropertiesCount;
		[FieldOffset(16)] internal readonly FNV1aHash ObjectHash;
		
		// Array fields
		/// <summary>No two elements are equal: <c>#unique [ ... ]</c>.</summary>
		[FieldOffset(2)] public readonly bool EnforceUniqueElements;
		[FieldOffset(4)] private readonly int _elementIndex;

		/// <summary>
		/// Of a <c>#unique(key) [ { ... } ]</c>: the property of the element, among the element's own, that no two elements have
		/// the same value of. -1 if the elements themselves are compared.
		/// </summary>
		[FieldOffset(8)] public readonly int UniquePropertyIndex;

		// String fields
		[FieldOffset(2)] public readonly JsonStringOptions StringOptions;
		[FieldOffset(4)] public readonly uint MinLength;
		[FieldOffset(8)] public readonly uint MaxLength;
		
		// Number fields
		[FieldOffset(2)] private readonly byte _numberOptions;
		/// <summary>Of a whole number that isn't <see cref="IsUnsigned"/>. The smallest <c>long</c> without a minimum.</summary>
		[FieldOffset(8)] public readonly long MinLong;
		[FieldOffset(8)] public readonly ulong MinULong;
		[FieldOffset(8)] public readonly double MinDouble;
		/// <summary>Of a whole number that isn't <see cref="IsUnsigned"/>. The largest <c>long</c> without a maximum.</summary>
		[FieldOffset(16)] public readonly long MaxLong;
		[FieldOffset(16)] public readonly ulong MaxULong;
		[FieldOffset(16)] public readonly double MaxDouble;

		public int ArrayElementSchemaIndex => SchemaAnyIndex.Unmarked(_elementIndex);

		/// <summary><see cref="ArrayElementSchemaIndex"/>, or negative in a loaded schema if any value will do (<see cref="SchemaAnyIndex"/>).</summary>
		internal int ElementToCheck => _elementIndex;

		public bool CanBeEmpty => (StringOptions & JsonStringOptions.CanBeEmpty) != 0;
		public bool HasMinLength => (StringOptions & JsonStringOptions.MinLength) != 0;
		public bool HasMaxLength => (StringOptions & JsonStringOptions.MaxLength) != 0;
		public bool HasAnyLengthBound => (StringOptions & JsonStringOptions.InRange) != 0;
		
		public JsonNumberOptions NumberOptions => IsUnsigned
			? JsonNumberOptions.WholeNumber | JsonNumberOptions.InRange
			: (JsonNumberOptions)_numberOptions;

		public bool IsWholeNumber => (_numberOptions & ((byte)JsonNumberOptions.WholeNumber | Unsigned)) != 0;

		/// <summary>
		/// A whole number with a maximum that no <c>long</c> can hold: its limits are <see cref="MinULong"/> and <see cref="MaxULong"/>,
		/// and it has both.
		/// </summary>
		public bool IsUnsigned => (_numberOptions & Unsigned) != 0;

		/// <summary>A whole number that isn't <see cref="IsUnsigned"/>.</summary>
		internal bool IsLong => (_numberOptions & (byte)JsonNumberOptions.WholeNumber) != 0;

		public bool HasMinBound => (_numberOptions & (byte)JsonNumberOptions.MinBound) != 0;
		public bool HasMaxBound => (_numberOptions & (byte)JsonNumberOptions.MaxBound) != 0;
		public bool HasAnyBound => (_numberOptions & (byte)JsonNumberOptions.InRange) != 0;

		/// <summary>At most 64 different values fit it, apart from null: a set of them is one word.</summary>
		internal bool HasFewValues => Type switch
		{
			JsonSchemaType.Boolean => true,
			JsonSchemaType.Number => IsWholeNumber && HasMinBound && HasMaxBound && (ulong)(MaxLong - MinLong) < 64,
			_ => false
		};
		
		internal static RuntimeJsonSchemaNode Any => CreateAny();
		internal static RuntimeJsonSchemaNode Boolean => CreateBoolean();
		
		// Fields overlap (explicit layout), so every constructor clears the whole node first
		// and then writes only the fields of its type.
		private RuntimeJsonSchemaNode(JsonSchemaType type)
		{
			this = default;
			Type = type;
		}

		private RuntimeJsonSchemaNode(in RuntimeJsonSchemaNode source, bool isNullable)
		{
			this = source;
			IsNullable = isNullable;
		}

		private RuntimeJsonSchemaNode(int elementSchemaIndex, bool enforceUnique, int uniquePropertyIndex)
		{
			this = default;
			Type = JsonSchemaType.Array;
			_elementIndex = elementSchemaIndex;
			EnforceUniqueElements = enforceUnique;
			UniquePropertyIndex = uniquePropertyIndex;
		}

		private RuntimeJsonSchemaNode(JsonNumberOptions options, long min, long max)
		{
			this = default;
			Type = JsonSchemaType.Number;
			_numberOptions = OptionBits(options);

			// So that one comparison checks both limits, whichever are set
			MinLong = HasMinBound ? min : long.MinValue;
			MaxLong = HasMaxBound ? max : long.MaxValue;
		}

		private RuntimeJsonSchemaNode(ulong min, ulong max)
		{
			this = default;
			Type = JsonSchemaType.Number;
			_numberOptions = (byte)JsonNumberOptions.InRange | Unsigned;
			MinULong = min;
			MaxULong = max;
		}

		private RuntimeJsonSchemaNode(JsonNumberOptions options, double min, double max)
		{
			this = default;
			Type = JsonSchemaType.Number;
			_numberOptions = OptionBits(options);
			MinDouble = min;
			MaxDouble = max;
		}

		// "Everything" in an Inspector sets the bits without a name too
		private static byte OptionBits(JsonNumberOptions options)
		{
			return (byte)(options & (JsonNumberOptions.WholeNumber | JsonNumberOptions.InRange));
		}

		private RuntimeJsonSchemaNode(JsonStringOptions options, uint minLength, uint maxLength)
		{
			this = default;
			Type = JsonSchemaType.String;
			StringOptions = options;
			MinLength = minLength;
			MaxLength = maxLength;
		}

		private RuntimeJsonSchemaNode(int propertiesStartIndex, int requiredPropertiesCount,
			int optionalPropertiesCount, bool allowAdditionalProperties)
		{
			this = default;
			Type = JsonSchemaType.Object;
			PropertiesStartIndex = propertiesStartIndex;
			RequiredPropertiesCount = requiredPropertiesCount;
			OptionalPropertiesCount = optionalPropertiesCount;
			AllowAdditionalProperties = allowAdditionalProperties;
		}

		internal static RuntimeJsonSchemaNode CreateArray(int elementSchemaIndex, bool enforceUnique = false,
			int uniquePropertyIndex = -1)
		{
			return new RuntimeJsonSchemaNode(elementSchemaIndex, enforceUnique, uniquePropertyIndex);
		}

		internal static RuntimeJsonSchemaNode CreateNumber(JsonNumberOptions options, long min, long max)
		{
			return new RuntimeJsonSchemaNode(options, min, max);
		}

		/// <summary>A whole number from <paramref name="min"/> to <paramref name="max"/>: the same node as for a <c>long</c>, if that can hold them.</summary>
		internal static RuntimeJsonSchemaNode CreateNumber(ulong min, ulong max)
		{
			return max > long.MaxValue
				? new RuntimeJsonSchemaNode(min, max)
				: new RuntimeJsonSchemaNode(JsonNumberOptions.WholeNumber | JsonNumberOptions.InRange, (long)min, (long)max);
		}

		internal static RuntimeJsonSchemaNode CreateNumber(JsonNumberOptions options, double min, double max)
		{
			return new RuntimeJsonSchemaNode(options, min, max);
		}

		internal static RuntimeJsonSchemaNode CreateString(JsonStringOptions options, uint minLength, uint maxLength)
		{
			return new RuntimeJsonSchemaNode(options, minLength, maxLength);
		}

		internal static RuntimeJsonSchemaNode CreateBoolean()
		{
			return new RuntimeJsonSchemaNode(JsonSchemaType.Boolean);
		}

		internal static RuntimeJsonSchemaNode CreateAny()
		{
			return new RuntimeJsonSchemaNode(JsonSchemaType.Any);
		}

		internal static RuntimeJsonSchemaNode CreateObject(int propertiesStartIndex, int requiredPropertiesCount,
			int optionalPropertiesCount, bool allowAdditionalProperties)
		{
			return new RuntimeJsonSchemaNode(propertiesStartIndex, requiredPropertiesCount, optionalPropertiesCount,
				allowAdditionalProperties);
		}

		/// <summary>The same node, but with this <see cref="IsNullable"/>.</summary>
		internal RuntimeJsonSchemaNode WithNullable(bool isNullable)
		{
			return new RuntimeJsonSchemaNode(in this, isNullable);
		}

		public bool Equals(RuntimeJsonSchemaNode other)
		{
			if (Type != other.Type || IsNullable != other.IsNullable)
				return false;

			return Type switch
			{
				JsonSchemaType.None or JsonSchemaType.Any or JsonSchemaType.Boolean => true,
				
				JsonSchemaType.String => StringOptions == other.StringOptions
				                         && MinLength == other.MinLength
				                         && MaxLength == other.MaxLength,
				
				JsonSchemaType.Number => _numberOptions == other._numberOptions
				                         && MinLong == other.MinLong
				                         && MaxLong == other.MaxLong,
				
				JsonSchemaType.Array => ArrayElementSchemaIndex == other.ArrayElementSchemaIndex &&
				                        EnforceUniqueElements == other.EnforceUniqueElements &&
				                        UniquePropertyIndex == other.UniquePropertyIndex,
				
				JsonSchemaType.Object => PropertiesStartIndex == other.PropertiesStartIndex &&
				                         RequiredPropertiesCount == other.RequiredPropertiesCount &&
				                         OptionalPropertiesCount == other.OptionalPropertiesCount &&
				                         AllowAdditionalProperties == other.AllowAdditionalProperties,
				_ => false
			};
		}

		public override bool Equals(object obj)
		{
			return obj is RuntimeJsonSchemaNode other && Equals(other);
		}

		public override int GetHashCode()
		{
			const int magic = 397;
			
			var hash = (int)Type | (IsNullable ? 1 << 16 : 0);

			// Deterministic FNV-1a hash
			switch (Type)
			{
				case JsonSchemaType.String:
					hash = (hash * magic) ^ (int)StringOptions;
					hash = (hash * magic) ^ MinLength.GetHashCode();
					hash = (hash * magic) ^ MaxLength.GetHashCode();
					break;
				case JsonSchemaType.Number:
					hash = (hash * magic) ^ _numberOptions;
					hash = (hash * magic) ^ MinLong.GetHashCode();
					hash = (hash * magic) ^ MaxLong.GetHashCode();
					break;
				case JsonSchemaType.Array:
					hash = (hash * magic) ^ ArrayElementSchemaIndex;
					hash = (hash * magic) ^ EnforceUniqueElements.GetHashCode();
					hash = (hash * magic) ^ UniquePropertyIndex;
					break;
				case JsonSchemaType.Object:
					hash = (hash * magic) ^ PropertiesStartIndex;
					hash = (hash * magic) ^ RequiredPropertiesCount;
					hash = (hash * magic) ^ OptionalPropertiesCount;
					hash = (hash * magic) ^ AllowAdditionalProperties.GetHashCode();
					break;
			}
			
			return hash;
		}

		public static bool operator ==(RuntimeJsonSchemaNode left, RuntimeJsonSchemaNode right)
		{
			return left.Equals(right);
		}

		public static bool operator !=(RuntimeJsonSchemaNode left, RuntimeJsonSchemaNode right)
		{
			return !left.Equals(right);
		}
	}
}