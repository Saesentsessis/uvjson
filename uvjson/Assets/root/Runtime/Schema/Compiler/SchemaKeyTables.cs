using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Utils;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Compiler
{
	/// <summary>
	/// A perfect hash table per schema object, from a key's text to its property: one probe, then one comparison. Derived
	/// from the schema when <see cref="NativeJsonSchema"/> copies it, never stored in an asset.
	/// </summary>
	/// <remarks>
	/// <para>The object whose properties start at <c>i</c> has the <see cref="BytesPerProperty"/> bytes per property from
	/// <c>i</c> × <see cref="BytesPerProperty"/> on: one byte per slot (the property's index in the object, 0 in an empty
	/// slot, which the comparison rejects), and in the last 4 bytes the seed of its hash.</para>
	/// <para>A seed of 0 means no table: more than <see cref="MaxProperties"/> properties, or no seed was found that gives
	/// every key a slot of its own. Keys longer than <see cref="MaxKeyLength"/> and keys that aren't plain
	/// (<see cref="SchemaKeyTable.IsPlain"/>) aren't in the table.</para>
	/// </remarks>
	[BurstCompile]
	internal static unsafe class SchemaKeyTables
	{
		public const int BytesPerProperty = 8;
		public const int MaxProperties = 64;

		/// <summary>The key and its closing quote are in 16 units.</summary>
		public const int MaxKeyLength = 15;

		// About 3000 are expected at worst (64 properties); a few for most objects
		private const int MaxAttempts = 1 << 15;

		/// <summary>Where the tables start, from the start of the key block: after the keys and their padding, aligned.</summary>
		public static int OffsetFrom(int keyByteCount) => (keyByteCount + NativeJsonSchema.KeyPaddingBytes + 7) & ~7;

		/// <summary>The table's seed, or 0 without a table.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static uint Seed(byte* table, int count) => *(uint*)(table + count * BytesPerProperty - 4);

		/// <summary>
		/// The slot of a key: <paramref name="low"/> and <paramref name="high"/> are its bytes 0-7 and 8-15, zero after its end.
		/// </summary>
		/// <remarks>An object has 4 slots per property, counted as the next power of two.</remarks>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int Slot(ulong low, ulong high, uint seed, int count)
		{
			var shift = 30 + math.lzcnt((uint)(count - 1));

			return (int)(((low ^ math.rol(high, 29)) * (seed * 0x1_0000_0001ul)) >> shift);
		}

		/// <summary>Fills the tables of every object among <paramref name="nodes"/>.</summary>
		/// <param name="keys">The key block, padded.</param>
		/// <param name="tables"><see cref="BytesPerProperty"/> zeroed bytes per property, 8-byte aligned.</param>
		[BurstCompile(DisableSafetyChecks = true)]
		public static void Build([NoAlias] RuntimeJsonSchemaNode* nodes, int nodeCount,
			[NoAlias] RuntimeJsonSchemaProperty* properties, [NoAlias] byte* keys, [NoAlias] byte* tables)
		{
			for (var i = 0; i < nodeCount; i++)
			{
				if (nodes[i].Type != JsonSchemaType.Object)
					continue;

				var start = nodes[i].PropertiesStartIndex;
				var count = nodes[i].RequiredPropertiesCount + nodes[i].OptionalPropertiesCount;

				if (count > 0 && count <= MaxProperties)
					Build(properties + start, count, keys, tables + (long)start * BytesPerProperty);
			}
		}

		private static void Build(RuntimeJsonSchemaProperty* properties, int count, byte* keys, byte* table)
		{
			var low = stackalloc ulong[MaxProperties];
			var high = stackalloc ulong[MaxProperties];
			var indices = stackalloc byte[MaxProperties];
			var keyCount = 0;

			for (var i = 0; i < count; i++)
			{
				var length = properties[i].PlainKeyLength;

				if (length < 0 || length > MaxKeyLength)
					continue;

				var key = keys + properties[i].KeyOffset;
				low[keyCount] = MemoryUtils.Load64(key) & LowMask(length);
				high[keyCount] = MemoryUtils.Load64(key + 8) & HighMask(length);
				indices[keyCount++] = (byte)i;
			}

			var random = 0x9E37_79B9u;

			for (var attempt = 0; attempt < MaxAttempts; attempt++)
			{
				random ^= random << 13;
				random ^= random >> 17;
				random ^= random << 5;

				var seed = random | 1;

				if (IsPerfect(low, high, keyCount, seed, count) == false)
					continue;

				for (var k = 0; k < keyCount; k++)
					table[Slot(low[k], high[k], seed, count)] = indices[k];

				*(uint*)(table + count * BytesPerProperty - 4) = seed;
				return;
			}
		}

		private static bool IsPerfect(ulong* low, ulong* high, int keyCount, uint seed, int count)
		{
			// 4 slots for each of up to 64 properties
			var taken = stackalloc ulong[4];
			UnsafeUtility.MemClear(taken, 4 * sizeof(ulong));

			for (var k = 0; k < keyCount; k++)
			{
				var slot = Slot(low[k], high[k], seed, count);
				var bit = 1ul << (slot & 63);

				if ((taken[slot >> 6] & bit) != 0)
					return false;

				taken[slot >> 6] |= bit;
			}

			return true;
		}

		/// <summary>The bytes of a key of 1 to <see cref="MaxKeyLength"/> units among the first 8.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static ulong LowMask(int keyLength) => ulong.MaxValue >> (64 - 8 * math.min(keyLength, 8));

		/// <summary>The bytes of a key of 1 to <see cref="MaxKeyLength"/> units among the second 8.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static ulong HighMask(int keyLength) => (1ul << (8 * math.max(keyLength - 8, 0))) - 1;
	}
}
