namespace Saesentsessis.Json.Schema.Validation.Core.Characters
{
	/// <summary>
	/// Raw character classes of one 64-unit block, before any string or escape logic: bit <c>i</c> is unit <c>i</c>.
	/// Produced per encoding and per instruction set (<see cref="Utf8CharacterClassifier"/>), consumed by
	/// <see cref="JsonStructuralScanner"/>.
	/// </summary>
	internal struct JsonCharacterMasks
	{
		/// <summary>'"', escaped or not.</summary>
		public ulong Quote;

		/// <summary>'\', escaped or not.</summary>
		public ulong Backslash;

		/// <summary>The structural operators '{', '}', '[', ']', ':' and ','.</summary>
		public ulong Operator;

		/// <summary>JSON whitespace: ' ', '\t', '\n' and '\r'.</summary>
		public ulong Whitespace;

		/// <summary>Control characters, below U+0020 (whitespace included): invalid raw inside a string.</summary>
		public ulong Control;

		/// <summary>
		/// From the classifier: UTF-8 bytes of 0x80 and up, UTF-16 high surrogates. After
		/// <see cref="ICodeUnits.UnicodeErrors"/>, the units where an ill-formed character is detected; a string holding
		/// one goes through the scalar scan.
		/// </summary>
		public ulong Unicode;

		/// <summary>UTF-16 low surrogates (the UTF-8 classifiers leave it zero).</summary>
		public ulong UnicodeTrail;
	}
}
