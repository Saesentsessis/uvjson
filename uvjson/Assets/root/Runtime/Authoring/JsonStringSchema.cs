using System;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Authoring
{
	[Serializable]
	public sealed class JsonStringSchema : IJsonSchemaNode
	{
		[SerializeField] private bool canBeEmpty = true;

		// [Tooltip("Optional Regex pattern for validation.")]
		// [SerializeField] private string regex;

		public JsonSchemaType Type => JsonSchemaType.String;
		public bool CanBeEmpty => canBeEmpty;
		//public string Regex => regex;
	}
}