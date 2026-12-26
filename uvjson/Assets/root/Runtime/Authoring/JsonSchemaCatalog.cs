using System;
using System.Text;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Authoring
{
	/// <summary>The schemas made from C# types during a build. It exists only in players, and in the project while it builds.</summary>
	internal sealed class JsonSchemaCatalog : ScriptableObject
	{
		/// <summary>Where it is in a <c>Resources</c> folder.</summary>
		public const string ResourcePath = "uvjson/Schemas";

		// Sorted by ordinal value, for the binary search
		[SerializeField] private string[] typeNames = Array.Empty<string>();
		[SerializeField] private JsonSchemaDataBlob[] schemas = Array.Empty<JsonSchemaDataBlob>();

		/// <summary>
		/// A name that is the same in the Editor and in a player: without versions, and without the assemblies of the system, which differ
		/// between runtimes.
		/// </summary>
		public static string NameOf(Type type)
		{
			var builder = new StringBuilder();
			AppendName(builder, type);

			return builder.ToString();
		}

		/// <summary>Whether a type comes with .NET and not with Unity, a package or the project.</summary>
		public static bool IsFromSystem(Type type)
		{
			if (type.Assembly == typeof(object).Assembly)
				return true;

			var name = type.Assembly.GetName().Name;

			return name is "mscorlib" or "netstandard" or "System" || name.StartsWith("System.", StringComparison.Ordinal);
		}

		private static void AppendName(StringBuilder builder, Type type)
		{
			if (type.IsArray)
			{
				AppendName(builder, type.GetElementType());
				builder.Append('[').Append(',', type.GetArrayRank() - 1).Append(']');
				return;
			}

			var isGeneric = type.IsGenericType;
			builder.Append(isGeneric ? type.GetGenericTypeDefinition().FullName : type.FullName);

			if (isGeneric)
			{
				var separator = '<';

				foreach (var argument in type.GetGenericArguments())
				{
					builder.Append(separator);
					AppendName(builder, argument);
					separator = ',';
				}

				builder.Append('>');
			}

			if (IsFromSystem(type) == false)
				builder.Append('@').Append(type.Assembly.GetName().Name);
		}

		internal void Inject(string[] sortedTypeNames, JsonSchemaDataBlob[] schemasOfTypes)
		{
			typeNames = sortedTypeNames;
			schemas = schemasOfTypes;
		}

		public bool TryFind(Type type, out JsonSchemaView schema)
		{
			var index = Array.BinarySearch(typeNames, NameOf(type), StringComparer.Ordinal);

			// An asset from another version of the package has no usable schemas, and says so in the log
			schema = index >= 0 && schemas[index] != null ? schemas[index].RuntimeSchema.AsView() : default;

			return schema.IsCreated;
		}
	}
}
