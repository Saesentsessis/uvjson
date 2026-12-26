using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Utils
{
	[BurstCompile]
	internal static partial class ParsingUtils
	{
		/// <summary>
		/// Digits from 0 to 9 inclusive
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool IsAsciiDigit(char c) => c is >= '0' and <= '9';
		
		/// <summary>
		/// Lower and upper-case english hex letters
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool IsAsciiHexLetter(char c) => c is >= 'a' and <= 'f' or >= 'A' and <= 'F';
		
		/// <summary>
		/// Lower and upper-case english letters
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool IsAsciiLetter(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z';
		
		/// <summary>
		/// Digits from 0 to 9 inclusive
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool IsAsciiDigit(byte c) => c is >= (byte)'0' and <= (byte)'9';
		
		/// <summary>
		/// Lower and upper-case english hex letters
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool IsAsciiHexLetter(byte c) => c is >= (byte)'a' and <= (byte)'f' or >= (byte)'A' and <= (byte)'F';
		
		/// <summary>
		/// Lower and upper-case english letters
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool IsAsciiLetter(byte c) => c is >= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z';
	}
}