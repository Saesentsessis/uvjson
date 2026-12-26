namespace Saesentsessis.Json.Schema.Rules
{
	/// <summary>
	/// A rule that needs scratch memory in the context, because it validates against a schema. <see cref="RuleList{TRule}.CreateContext"/>
	/// asks for it.
	/// </summary>
	public interface IScratchUser
	{
		/// <summary>See <see cref="JsonValidationContext.ScratchWordsFor"/>.</summary>
		int ScratchWordsFor(int maxDepth);
	}
}
