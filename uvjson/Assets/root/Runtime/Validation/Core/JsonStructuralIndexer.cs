using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Validation.Core
{
	/// <summary>
	/// Turns structural bitmasks into a list of unit positions (simdjson's "flatten"), for a stage 2 that walks an
	/// index instead of the masks.
	/// </summary>
	internal static unsafe class JsonStructuralIndexer
	{
		/// <summary>
		/// Entries past the written ones that <see cref="Flatten"/> may overwrite: the output buffer needs this much
		/// room after its last valid entry.
		/// </summary>
		public const int Slack = 16;

		/// <summary>
		/// Writes <paramref name="position"/> plus the index of every set bit of <paramref name="bits"/>, lowest first.
		/// Returns the end of the written entries.
		/// </summary>
		/// <remarks>Writes in unconditional groups of eight while the count allows, so it may write up to
		/// <see cref="Slack"/> - 1 garbage entries after the returned end.</remarks>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static uint* Flatten(uint* output, uint position, ulong bits)
		{
			var count = math.countbits(bits);

			for (var i = 0; i < 8; i++)
			{
				output[i] = position + (uint)math.tzcnt(bits);
				bits &= bits - 1;
			}

			if (count > 8)
			{
				for (var i = 8; i < 16; i++)
				{
					output[i] = position + (uint)math.tzcnt(bits);
					bits &= bits - 1;
				}

				if (count > 16)
				{
					var next = output + 16;

					while (bits != 0)
					{
						*next++ = position + (uint)math.tzcnt(bits);
						bits &= bits - 1;
					}
				}
			}

			return output + count;
		}
	}
}
