using System;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Authoring
{
	[Serializable]
	public sealed class JsonStringSchema : IJsonSchemaNode
	{
		[SerializeField] private JsonStringOptions options;
		
		[SerializeField, HideInInspector] private uint min;
		[SerializeField, HideInInspector] private uint max;
		[SerializeField, HideInInspector] private bool nullable;

		// [Tooltip("Optional Regex pattern for validation.")]
		// [SerializeField] private string regex;

		public JsonSchemaType Type => JsonSchemaType.String;
		public bool IsNullable => nullable;
		public JsonStringOptions Options => options;
		public uint MinLength => min;
		public uint MaxLength => max;
		//public string Regex => regex;
	}
}