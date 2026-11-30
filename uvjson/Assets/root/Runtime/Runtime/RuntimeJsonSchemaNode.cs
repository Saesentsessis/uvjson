using System;
using System.Runtime.InteropServices;
using Saesentsessis.Json.Schema.Authoring;

namespace Saesentsessis.Json.Schema.Runtime
{
	[StructLayout(LayoutKind.Explicit, Size = 24, Pack = 8)]
	public readonly struct RuntimeJsonSchemaNode : IEquatable<RuntimeJsonSchemaNode>
	{
		[FieldOffset(0)] public readonly JsonSchemaType Type;
		
		// Object fields
		[FieldOffset(2)] public readonly bool AllowAdditionalProperties;
		[FieldOffset(3)] public readonly bool IsCircularReference;
		[FieldOffset(4)] public readonly int PropertiesStartIndex;
		[FieldOffset(8)] public readonly int RequiredPropertiesCount;
		[FieldOffset(12)] public readonly int OptionalPropertiesCount;
		[FieldOffset(16)] public readonly FNV1aHash ObjectHash;
		
		// Array fields
		[FieldOffset(2)] public readonly bool EnforceUniqueElements; // ToDo: unsupported
		[FieldOffset(4)] public readonly int ArrayElementSchemaIndex;

		// String fields
		[FieldOffset(2)] public readonly JsonStringOptions StringOptions;
		[FieldOffset(4)] public readonly uint MinLength;
		[FieldOffset(8)] public readonly uint MaxLength;
		
		// Number fields
		[FieldOffset(2)] public readonly JsonNumberOptions NumberOptions;
		[FieldOffset(8)] public readonly long MinLong;
		[FieldOffset(8)] public readonly double MinDouble;
		[FieldOffset(16)] public readonly long MaxLong;
		[FieldOffset(16)] public readonly double MaxDouble;

		public bool CanBeEmpty => (StringOptions & JsonStringOptions.CanBeEmpty) != 0;
		public bool HasMinLength => (StringOptions & JsonStringOptions.MinLength) != 0;
		public bool HasMaxLength => (StringOptions & JsonStringOptions.MaxLength) != 0;
		public bool HasAnyLengthBound => (StringOptions & JsonStringOptions.InRange) != 0;
		
		public bool IsWholeNumber => (NumberOptions & JsonNumberOptions.WholeNumber) != 0;
		public bool HasMinBound => (NumberOptions & JsonNumberOptions.MinBound) != 0;
		public bool HasMaxBound => (NumberOptions & JsonNumberOptions.MaxBound) != 0;
		public bool HasAnyBound => (NumberOptions & JsonNumberOptions.InRange) != 0;
		
		public static RuntimeJsonSchemaNode Null => CreateNull();
		public static RuntimeJsonSchemaNode Boolean => CreateBoolean();
		
		// Fields overlap (explicit layout), so every constructor clears the whole node first
		// and then writes only the fields of its type.
		private RuntimeJsonSchemaNode(JsonSchemaType type)
		{
			this = default;
			Type = type;
		}

		private RuntimeJsonSchemaNode(int elementSchemaIndex, bool enforceUnique)
		{
			this = default;
			Type = JsonSchemaType.Array;
			ArrayElementSchemaIndex = elementSchemaIndex;
			EnforceUniqueElements = enforceUnique;
		}

		private RuntimeJsonSchemaNode(JsonNumberOptions options, long min, long max)
		{
			this = default;
			Type = JsonSchemaType.Number;
			NumberOptions = options;
			MinLong = min;
			MaxLong = max;
		}

		private RuntimeJsonSchemaNode(JsonNumberOptions options, double min, double max)
		{
			this = default;
			Type = JsonSchemaType.Number;
			NumberOptions = options;
			MinDouble = min;
			MaxDouble = max;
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

		public static RuntimeJsonSchemaNode CreateArray(int elementSchemaIndex, bool enforceUnique = false)
		{
			return new RuntimeJsonSchemaNode(elementSchemaIndex, enforceUnique);
		}

		public static RuntimeJsonSchemaNode CreateNumber(JsonNumberOptions options, long min, long max)
		{
			return new RuntimeJsonSchemaNode(options, min, max);
		}

		public static RuntimeJsonSchemaNode CreateNumber(JsonNumberOptions options, double min, double max)
		{
			return new RuntimeJsonSchemaNode(options, min, max);
		}

		public static RuntimeJsonSchemaNode CreateString(JsonStringOptions options, uint minLength, uint maxLength)
		{
			return new RuntimeJsonSchemaNode(options, minLength, maxLength);
		}

		public static RuntimeJsonSchemaNode CreateBoolean()
		{
			return new RuntimeJsonSchemaNode(JsonSchemaType.Boolean);
		}

		public static RuntimeJsonSchemaNode CreateNull()
		{
			return new RuntimeJsonSchemaNode(JsonSchemaType.Null);
		}

		public static RuntimeJsonSchemaNode CreateObject(int propertiesStartIndex, int requiredPropertiesCount,
			int optionalPropertiesCount, bool allowAdditionalProperties)
		{
			return new RuntimeJsonSchemaNode(propertiesStartIndex, requiredPropertiesCount, optionalPropertiesCount,
				allowAdditionalProperties);
		}

		public bool Equals(RuntimeJsonSchemaNode other)
		{
			if (Type != other.Type)
				return false;

			return Type switch
			{
				JsonSchemaType.Null or JsonSchemaType.Boolean => true,
				
				JsonSchemaType.String => StringOptions == other.StringOptions
				                         && MinLength == other.MinLength
				                         && MaxLength == other.MaxLength,
				
				JsonSchemaType.Number => NumberOptions == other.NumberOptions
				                         && MinLong == other.MinLong
				                         && MaxLong == other.MaxLong,
				
				JsonSchemaType.Array => ArrayElementSchemaIndex == other.ArrayElementSchemaIndex &&
				                        EnforceUniqueElements == other.EnforceUniqueElements,
				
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
			
			var hash = (int)Type;

			// Deterministic FNV-1a hash
			switch (Type)
			{
				case JsonSchemaType.String:
					hash = (hash * magic) ^ (int)StringOptions;
					hash = (hash * magic) ^ MinLength.GetHashCode();
					hash = (hash * magic) ^ MaxLength.GetHashCode();
					break;
				case JsonSchemaType.Number:
					hash = (hash * magic) ^ (int)NumberOptions;
					hash = (hash * magic) ^ MinLong.GetHashCode();
					hash = (hash * magic) ^ MaxLong.GetHashCode();
					break;
				case JsonSchemaType.Array:
					hash = (hash * magic) ^ ArrayElementSchemaIndex;
					hash = (hash * magic) ^ EnforceUniqueElements.GetHashCode();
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