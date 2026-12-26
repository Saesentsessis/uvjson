using Unity.Burst.Intrinsics;

namespace Saesentsessis.Json.Schema.Validation.Core.Characters
{
	/// <summary>
	/// What stage 1's Unicode check carries from one block to the next (<see cref="ICodeUnits.UnicodeErrors"/>).
	/// </summary>
	internal struct JsonUnicodeState
	{
		/// <summary>UTF-8: the last 32 bytes of the last block checked (only the last 3 matter: ASCII if blocks were skipped).</summary>
		public v256 Previous;

		/// <summary>UTF-8: the previous block's last 3 bytes hold a byte of 0x80 and up.</summary>
		public bool PreviousNonAscii;

		/// <summary>UTF-16: 1 when the previous block ended in a high surrogate.</summary>
		public ulong CarryHigh;
	}
}
