/// <summary>One build of the validators to time: the current package, or a renamed copy of another version.</summary>
public unsafe interface IBenchVariant
{
	/// <summary>Validates a document <paramref name="count"/> times in one Burst call; true if it was valid.</summary>
	/// <param name="kind">Bit 0: UTF-16. Bit 1: against <paramref name="schema"/>. 4: compile the data, which is a schema.</param>
	bool Run(int kind, byte* data, int length, string schema, int count);
}
