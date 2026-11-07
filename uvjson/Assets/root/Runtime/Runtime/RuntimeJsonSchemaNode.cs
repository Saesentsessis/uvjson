using System;
using System.Runtime.CompilerServices;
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
		[FieldOffset(2)] public readonly bool CanBeEmpty;
		
		// Number fields
		[FieldOffset(2)] public readonly JsonNumberOptions NumberOptions;
		[FieldOffset(8)] public readonly long MinLong;
		[FieldOffset(8)] public readonly double MinDouble;
		[FieldOffset(16)] public readonly long MaxLong;
		[FieldOffset(16)] public readonly double MaxDouble;

		public bool IsWholeNumber => (NumberOptions & JsonNumberOptions.WholeNumber) != 0;
		public bool HasMinBound => (NumberOptions & JsonNumberOptions.MinBound) != 0;
		public bool HasMaxBound => (NumberOptions & JsonNumberOptions.MaxBound) != 0;
		public bool HasAnyBound => (NumberOptions & JsonNumberOptions.InRange) != 0;
		
		public static RuntimeJsonSchemaNode Null => CreateNull();
		public static RuntimeJsonSchemaNode Boolean => CreateBoolean();
		
		public static RuntimeJsonSchemaNode CreateArray(int elementSchemaIndex, bool enforceUnique = false)
		{
			var result = new RuntimeJsonSchemaNode();
			
			Unsafe.AsRef(in result.Type) = JsonSchemaType.Array;
			Unsafe.AsRef(in result.ArrayElementSchemaIndex) = elementSchemaIndex;
			Unsafe.AsRef(in result.EnforceUniqueElements) = enforceUnique;

			return result;
		}

		public static RuntimeJsonSchemaNode CreateNumber(JsonNumberOptions options, long min, long max)
		{
			var result = new RuntimeJsonSchemaNode();
			
			Unsafe.AsRef(in result.Type) = JsonSchemaType.Number;
			Unsafe.AsRef(in result.NumberOptions) = options;
			Unsafe.AsRef(in result.MinLong) = min;
			Unsafe.AsRef(in result.MaxLong) = max;

			return result;
		}

		public static RuntimeJsonSchemaNode CreateNumber(JsonNumberOptions options, double min, double max)
		{
			var result = new RuntimeJsonSchemaNode();
			
			Unsafe.AsRef(in result.Type) = JsonSchemaType.Number;
			Unsafe.AsRef(in result.NumberOptions) = options;
			Unsafe.AsRef(in result.MinDouble) = min;
			Unsafe.AsRef(in result.MaxDouble) = max;

			return result;
		}

		public static RuntimeJsonSchemaNode CreateString(bool canBeEmpty)
		{
			var result = new RuntimeJsonSchemaNode();
			
			Unsafe.AsRef(in result.Type) = JsonSchemaType.String;
			Unsafe.AsRef(in result.CanBeEmpty) = canBeEmpty;
			
			return result;
		}

		public static RuntimeJsonSchemaNode CreateBoolean()
		{
			var result = new RuntimeJsonSchemaNode();
			
			Unsafe.AsRef(in result.Type) = JsonSchemaType.Boolean;
			
			return result;
		}

		public static RuntimeJsonSchemaNode CreateNull()
		{
			var result = new RuntimeJsonSchemaNode();
			
			Unsafe.AsRef(in result.Type) = JsonSchemaType.Null;
			
			return result;
		}

		public static RuntimeJsonSchemaNode CreateObject(int propertiesStartIndex, int requiredPropertiesCount,
			int optionalPropertiesCount, bool allowAdditionalProperties)
		{
			var result = new RuntimeJsonSchemaNode();
			
			Unsafe.AsRef(in result.Type) = JsonSchemaType.Object;
			Unsafe.AsRef(in result.PropertiesStartIndex) = propertiesStartIndex;
			Unsafe.AsRef(in result.RequiredPropertiesCount) = requiredPropertiesCount;
			Unsafe.AsRef(in result.OptionalPropertiesCount) = optionalPropertiesCount;
			Unsafe.AsRef(in result.AllowAdditionalProperties) = allowAdditionalProperties;
			
			return result;
		}

		public bool Equals(RuntimeJsonSchemaNode other)
		{
			if (Type != other.Type)
				return false;

			return Type switch
			{
				JsonSchemaType.Null or JsonSchemaType.Boolean => true,
				
				JsonSchemaType.String => CanBeEmpty == other.CanBeEmpty,
				
				JsonSchemaType.Number => NumberOptions == other.NumberOptions && MinLong == other.MinLong &&
				                         MaxLong == other.MaxLong,
				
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
			var hash = (int)Type;

			// Deterministic FNV-1a hash
			switch (Type)
			{
				case JsonSchemaType.String:
					hash = (hash * 397) ^ CanBeEmpty.GetHashCode();
					break;
				case JsonSchemaType.Number:
					hash = (hash * 397) ^ (int)NumberOptions;
					hash = (hash * 397) ^ MinLong.GetHashCode();
					hash = (hash * 397) ^ MaxLong.GetHashCode();
					break;
				case JsonSchemaType.Array:
					hash = (hash * 397) ^ ArrayElementSchemaIndex;
					hash = (hash * 397) ^ EnforceUniqueElements.GetHashCode();
					break;
				case JsonSchemaType.Object:
					hash = (hash * 397) ^ PropertiesStartIndex;
					hash = (hash * 397) ^ RequiredPropertiesCount;
					hash = (hash * 397) ^ OptionalPropertiesCount;
					hash = (hash * 397) ^ AllowAdditionalProperties.GetHashCode();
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