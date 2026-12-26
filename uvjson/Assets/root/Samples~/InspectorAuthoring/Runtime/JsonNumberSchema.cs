using System;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Authoring
{
	[Serializable]
	public sealed class JsonNumberSchema : IJsonSchemaNode
	{
		[SerializeField] private JsonNumberOptions options = JsonNumberOptions.WholeNumber;

		[SerializeField, HideInInspector] private long min;
		[SerializeField, HideInInspector] private long max;
		[SerializeField, HideInInspector] private bool nullable;

		public JsonSchemaType Type => JsonSchemaType.Number;
		public bool IsNullable => nullable;
		public JsonNumberOptions Options => options;
		public long Min => min;
		public long Max => max;
	}
}