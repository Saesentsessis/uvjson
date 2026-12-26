using Saesentsessis.Json.Schema.Validation.Core.Characters;

namespace Saesentsessis.Json.Schema.Validation.Core.Structure
{
	/// <summary>
	/// How stage 2 receives the structural positions from a <see cref="JsonStructuralStream{TUnits}"/>: a window of
	/// flattened entries (<see cref="JsonStructuralIndexSource{TUnits}"/>). A source reading each block's mask was
	/// measured against it in step 4d and removed in 4i (it won only where nearly every unit is structural).
	/// Implemented by structs, so Burst specialises stage 2 per source.
	/// </summary>
	internal unsafe interface IStructuralSource<TUnits> where TUnits : struct, ICodeUnits
	{
		/// <param name="stream">Stage 1, owned by the caller (on its stack).</param>
		/// <param name="window">
		/// <see cref="JsonStructuralStream{TUnits}.WindowEntries"/> entries of scratch, for sources that flatten.
		/// </param>
		/// <param name="length">Length of the input in code units: what <see cref="Next"/> returns at the end.</param>
		void Initialize(JsonStructuralStream<TUnits>* stream, uint* window, int length);

		/// <summary>
		/// The next structural: its unit index, plus <see cref="JsonStructuralStream{TUnits}.EscapeFlag"/>. After the
		/// last one, the input length (no flag), on every call.
		/// </summary>
		uint Next();
	}
}
