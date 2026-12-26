using System;
using System.Collections.Generic;
using System.Reflection;
using Saesentsessis.Json.Schema.Attributes;
using UnityEditor;

namespace Saesentsessis.Editor.Json.Schema.CSharp
{
	/// <summary>The types that <see cref="JsonSchemaAttribute"/> marks, themselves or through an assembly.</summary>
	internal static class MarkedTypes
	{
		// They only change when scripts reload, and so does this
		private static readonly Lazy<HashSet<Type>> All = new(static () => new HashSet<Type>(Find(null)));

		public static bool Contains(Type type) => All.Value.Contains(type);

		/// <summary>Sorted by name, each once.</summary>
		/// <param name="isIncluded">Whether to include what an assembly marks, or null for all of them.</param>
		public static List<Type> Find(Predicate<Assembly> isIncluded)
		{
			var types = new HashSet<Type>();

			foreach (var type in TypeCache.GetTypesWithAttribute<JsonSchemaAttribute>())
			{
				if (type.IsDefined(typeof(JsonSchemaAttribute), false) && (isIncluded == null || isIncluded(type.Assembly)))
					types.Add(type);
			}

			foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
			{
				if (assembly.IsDynamic || (isIncluded != null && isIncluded(assembly) == false))
					continue;

				foreach (var attribute in assembly.GetCustomAttributes<JsonSchemaAttribute>())
				{
					if (attribute.Type != null)
						types.Add(attribute.Type);
				}
			}

			var result = new List<Type>(types);
			result.Sort(static (left, right) => string.CompareOrdinal(left.ToString(), right.ToString()));

			return result;
		}
	}
}
