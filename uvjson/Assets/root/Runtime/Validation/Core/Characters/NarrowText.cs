using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Validation.Core.Characters
{
	/// <summary>Tests of 8 ASCII characters at a time in a general register (<see cref="ICodeUnits.LoadNarrow"/>).</summary>
	internal static class NarrowText
	{
		private const ulong Ones = 0x0101_0101_0101_0101ul;
		private const ulong Tops = 0x80 * Ones;

		/// <summary><see cref="ICodeUnits.UnitsBeforeQuote"/> without vectors.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int UnitsBeforeQuote(ulong low, ulong high)
		{
			var lowLength = math.tzcnt(ZeroBytes(low ^ '"' * Ones)) >> 3;
			var highLength = math.tzcnt(ZeroBytes(high ^ '"' * Ones)) >> 3;

			return lowLength + math.select(0, highLength, lowLength == 8);
		}

		/// <summary>0x80 in every byte that can't be in a plain key (<see cref="Runtime.SchemaKeyTable.IsPlain"/>); the quote
		/// isn't tested.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static ulong NotPlainBytes(ulong bytes)
		{
			var ascii = bytes & ~Tops;

			// The top bit of a sum: 0x20 and up, and no backslash
			var printable = ascii + (0x80 - 0x20) * Ones;
			var others = (ascii ^ '\\' * Ones) + 0x7F * Ones;

			return (~(printable & others) | bytes) & Tops;
		}

		/// <summary>0x80 in exactly the bytes that are <paramref name="wanted"/>.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static ulong BytesEqualTo(ulong bytes, byte wanted) => ~OtherBytes(bytes, wanted) & Tops;

		/// <summary>0x80 in exactly the bytes that are no space, tab, line feed or carriage return.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static ulong NotWhitespaceBytes(ulong bytes)
		{
			return OtherBytes(bytes, (byte)' ') & OtherBytes(bytes, (byte)'\t') & OtherBytes(bytes, (byte)'\n') &
			       OtherBytes(bytes, (byte)'\r') & Tops;
		}

		// The top bit of every byte that isn't the wanted one; no carry leaves a byte
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong OtherBytes(ulong bytes, byte wanted)
		{
			var difference = bytes ^ wanted * Ones;
			return ((difference & ~Tops) + 0x7F * Ones) | difference;
		}

		// 0x80 in every zero byte; above the lowest one maybe in others too
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong ZeroBytes(ulong bytes) => (bytes - Ones) & ~bytes & Tops;
	}
}
