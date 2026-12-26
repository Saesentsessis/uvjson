namespace Saesentsessis.Json.Schema.Validation.Core.Structure
{
	/// <summary>
	/// Stage 1 output for one 64-unit block (bit <c>i</c> is unit <c>i</c>), from <see cref="JsonStructuralScanner"/>.
	/// </summary>
	internal struct JsonBlockMasks
	{
		/// <summary>
		/// Where stage 2 stops: operators outside strings, opening quotes, and the first unit of every other token
		/// outside strings (numbers, literals and anything invalid).
		/// </summary>
		public ulong Structural;

		/// <summary>Unescaped quotes, opening and closing.</summary>
		public ulong Quote;

		/// <summary>
		/// Units preceded by an odd run of backslashes. Stage 1 doesn't check that an escape is valid: a string with
		/// an escaped unit goes through the scalar string scan, which reports the exact error.
		/// </summary>
		public ulong Escaped;

		/// <summary>
		/// Units that send the string holding them through the scalar scan: escaped units, and control characters and
		/// <see cref="JsonCharacterMasks.Unicode"/> units inside strings.
		/// </summary>
		public ulong Slow;
	}
}
