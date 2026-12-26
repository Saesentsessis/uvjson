namespace Saesentsessis.Json.Schema.Validation.Core.Characters
{
	/// <summary>
	/// The character classes stage 1 needs to validate escape sequences in one 64-unit block (bit <c>i</c> is unit
	/// <c>i</c>), from <see cref="EscapeClassifier"/>. Only computed for blocks that hold an escape.
	/// </summary>
	internal struct JsonEscapeMasks
	{
		/// <summary>The single-character escapes: '"', '\', '/', 'b', 'f', 'n', 'r' and 't'.</summary>
		public ulong Simple;

		/// <summary>'u', which four hex digits must follow.</summary>
		public ulong Unicode;

		/// <summary>Hex digits: '0'-'9', 'a'-'f', 'A'-'F'.</summary>
		public ulong Hex;

		/// <summary>'d' or 'D': a <c>\u</c> escape starting with it may be a surrogate, which the scalar scan pairs.</summary>
		public ulong D;
	}
}
