using System;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Rules
{
	/// <summary>
	/// An example of a component with rules. Add it to an object, pick rules and a document, and choose <i>Check Document</i> in its context
	/// menu, or call <see cref="Check"/> with a download.
	/// </summary>
	public sealed class DocumentCheck : MonoBehaviour
	{
		[SerializeField] private Utf8RuleList rules = new();
		[SerializeField] private TextAsset document;

		private JsonValidationContext _context;

		private void OnDisable()
		{
			_context.Dispose();
		}

		/// <summary>Whether the document passes all rules. Logs why not.</summary>
		/// <param name="utf8">For example <c>UnityWebRequest.downloadHandler.data</c>.</param>
		public bool Check(ReadOnlySpan<byte> utf8)
		{
			if (_context.IsCreated == false)
				_context = rules.CreateContext(Allocator.Persistent);

			if (rules.Validate(utf8, ref _context, out var failure))
				return true;

			Debug.LogError($"Rule {failure.RuleIndex + 1} failed: {failure.ToString(utf8)}", this);
			return false;
		}

		[ContextMenu("Check Document")]
		private void CheckDocument()
		{
			// The rules can have changed since the last time, and in edit mode nothing calls OnDisable
			_context.Dispose();

			if (document != null && Check(document.GetData<byte>()))
				Debug.Log($"{document.name} passes all rules.", this);

			_context.Dispose();
		}
	}
}
