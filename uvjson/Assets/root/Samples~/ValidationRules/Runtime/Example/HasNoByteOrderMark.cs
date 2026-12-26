using System;
using Saesentsessis.Json.Schema.Validation;

namespace Saesentsessis.Json.Schema.Rules
{
	/// <summary>
	/// An example of a rule of your own, and of one for a single encoding: the document doesn't start with a UTF-8 byte-order mark.
	/// <see cref="JsonValidator"/> skips it, but <see cref="UnityEngine.JsonUtility"/> throws if it is still there after decoding.
	/// </summary>
	[Serializable]
	public sealed class HasNoByteOrderMark : IUtf8Rule
	{
		public bool Validate(ReadOnlySpan<byte> utf8, ref JsonValidationContext context, out RuleFailure failure)
		{
			var hasMark = utf8.Length >= 3 && utf8[0] == 0xEF && utf8[1] == 0xBB && utf8[2] == 0xBF;

			failure = hasMark ? new RuleFailure("The document starts with a byte-order mark. Save it as UTF-8 without BOM.") : default;
			return hasMark == false;
		}
	}
}
