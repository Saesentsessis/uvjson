namespace Saesentsessis.Json.Schema.Validation.Core.Characters
{
	/// <summary>
	/// What <see cref="JsonStringLength{TUnits}"/> needs to know about <see cref="StringLengthClassifier.WindowUnits"/>
	/// units of a valid string. Bit i is unit i.
	/// </summary>
	internal struct JsonLengthMasks
	{
		/// <summary>'\'.</summary>
		public uint Backslash;

		/// <summary>'u'.</summary>
		public uint LetterU;

		/// <summary>UTF-8: continuation bytes. UTF-16, for code points only: low surrogates.</summary>
		public uint Uncounted;

		/// <summary>UTF-8: the leads of 4-byte characters, which are two UTF-16 units. UTF-16: none.</summary>
		public uint Supplementary;
	}
}
