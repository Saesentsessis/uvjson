using System.Runtime.CompilerServices;

namespace Saesentsessis.Json.Schema
{
	/// <summary>
	/// How a loaded schema (<see cref="NativeJsonSchema"/>) refers to a <c>#any</c> node: with a negative index, which the validators
	/// take for a value without a schema. So they need no check for the type. Schemas in files and those being compiled have the plain index.
	/// </summary>
	internal static class SchemaAnyIndex
	{
		// The top three bits are 110. References that aren't resolved yet are negative too, but small (111), and
		// NativeJsonSchema.InvalidNodeIndex is 100
		private const int Mark = unchecked((int)0xC0000000);
		private const int IndexBits = 29;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int Marked(int index) => Mark | index;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static int Unmarked(int index) => index >> IndexBits == Mark >> IndexBits ? index & ~Mark : index;
	}
}
