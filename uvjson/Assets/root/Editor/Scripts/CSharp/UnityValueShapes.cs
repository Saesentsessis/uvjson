using System;
using System.Collections.Generic;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema.CSharp
{
	/// <summary>
	/// Unity's own value types, whose JSON doesn't follow from their fields. Measured with <see cref="JsonUtility"/> on 2022.3 and 6000.3.
	/// </summary>
	internal static class UnityValueShapes
	{
		/// <summary>JsonUtility writes it, as "2", into the types whose layout Unity has changed.</summary>
		public const string VersionKey = "serializedVersion";

		private static readonly Dictionary<Type, (Type Element, string[] Names)> Shapes = new()
		{
			{ typeof(Vector2), (typeof(float), new[] { "x", "y" }) },
			{ typeof(Vector3), (typeof(float), new[] { "x", "y", "z" }) },
			{ typeof(Vector4), (typeof(float), new[] { "x", "y", "z", "w" }) },
			{ typeof(Quaternion), (typeof(float), new[] { "x", "y", "z", "w" }) },
			{ typeof(Color), (typeof(float), new[] { "r", "g", "b", "a" }) },
			{ typeof(Color32), (typeof(byte), new[] { "r", "g", "b", "a" }) },
			{ typeof(Rect), (typeof(float), new[] { "x", "y", "width", "height" }) },
			{ typeof(Vector2Int), (typeof(int), new[] { "x", "y" }) },
			{ typeof(Vector3Int), (typeof(int), new[] { "x", "y", "z" }) },
			{ typeof(RectInt), (typeof(int), new[] { "x", "y", "width", "height" }) },
			{ typeof(Bounds), (typeof(Vector3), new[] { "m_Center", "m_Extent" }) },
			{ typeof(BoundsInt), (typeof(Vector3Int), new[] { "m_Position", "m_Size" }) },
			{ typeof(LayerMask), (typeof(uint), new[] { "m_Bits" }) }
		};

		/// <summary>
		/// Whether JsonUtility reads something else without <see cref="VersionKey"/>: a <see cref="Rect"/> as zeros, and some masks as
		/// others, such as 0xFFFF as all layers.
		/// </summary>
		public static bool NeedsVersion(Type type) => type == typeof(Rect) || type == typeof(LayerMask);

		/// <param name="element">The type of all of its fields.</param>
		public static bool TryGet(Type type, out Type element, out string[] names)
		{
			var isKnown = Shapes.TryGetValue(type, out var shape);
			(element, names) = shape;

			return isKnown;
		}
	}
}
