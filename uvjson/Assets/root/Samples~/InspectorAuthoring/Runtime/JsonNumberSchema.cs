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
		[SerializeField, HideInInspector] private bool unsigned;
		[SerializeField, HideInInspector] private bool nullable;

		public JsonSchemaType Type => JsonSchemaType.Number;
		public bool IsNullable => nullable;
		public JsonNumberOptions Options => options;

		/// <summary>
		/// A whole number from 0 to 18446744073709551615, or the part of it between the limits that are switched on. <see cref="Min"/> and
		/// <see cref="Max"/> hold the bits of a <c>ulong</c> then.
		/// </summary>
		public bool IsUnsigned => unsigned && (options & JsonNumberOptions.WholeNumber) != 0;

		public long Min => min;
		public long Max => max;
	}
}