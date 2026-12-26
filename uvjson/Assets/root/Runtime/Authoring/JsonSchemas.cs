using System;
#if UNITY_EDITOR
using System.Runtime.CompilerServices;
#else
using System.Collections.Generic;
using UnityEngine;
#endif

namespace Saesentsessis.Json.Schema.Authoring
{
	/// <summary>The schemas of the types marked with <see cref="JsonSchemaAttribute"/>.</summary>
	/// <remarks>
	/// In the Editor a schema is made from the type when it is first asked for. Players have the ones that were made during the build, and
	/// can't make others: managed stripping may have removed fields by then.
	/// <para/>
	/// The schemas live until scripts reload or the application quits, so there is nothing to dispose. Call these methods on the main thread;
	/// the view that they return can go to any job.
	/// </remarks>
	public static class JsonSchemas
	{
#if UNITY_EDITOR
		private const string SourceTypeName = "Saesentsessis.Editor.Json.Schema.CSharp.GeneratedSchemas, Saesentsessis.Json.Schema.Editor";

		internal delegate bool SchemaSource(Type type, out JsonSchemaView schema, out string error);

		// Set by the Editor assembly, so that players don't contain any of the code that makes schemas
		internal static SchemaSource Source { get; set; }
#else
		// Finding a type in the catalog builds its name, which allocates
		private static readonly Dictionary<Type, JsonSchemaView> Views = new();

		// This reference also keeps the asset from being unloaded, and with it the memory of the schemas
		private static JsonSchemaCatalog _catalog;
#endif

		/// <summary>The schema of a type.</summary>
		/// <exception cref="InvalidOperationException">The type isn't marked, or no schema can be made from it. The message says why.</exception>
		public static JsonSchemaView For<T>() => For(typeof(T));

		/// <inheritdoc cref="For{T}"/>
		public static JsonSchemaView For(Type type)
		{
			if (type == null)
				throw new ArgumentNullException(nameof(type));

			if (TryFind(type, out var schema, out var error) == false)
				throw new InvalidOperationException(error);

			return schema;
		}

		/// <summary>The same as <see cref="For"/>, but returns false if there is no schema for the type.</summary>
		public static bool TryGet(Type type, out JsonSchemaView schema)
		{
			if (type == null)
				throw new ArgumentNullException(nameof(type));

			return TryFind(type, out schema, out _);
		}

#if UNITY_EDITOR
		private static bool TryFind(Type type, out JsonSchemaView schema, out string error)
		{
			// Not through [InitializeOnLoad], which would run only after some of the user's code that has it too
			if (Source == null)
				RuntimeHelpers.RunClassConstructor(Type.GetType(SourceTypeName, true).TypeHandle);

			return Source(type, out schema, out error);
		}
#else
		private static bool TryFind(Type type, out JsonSchemaView schema, out string error)
		{
			error = null;

			if (Views.TryGetValue(type, out schema))
				return true;

			if (_catalog == null)
				_catalog = Resources.Load<JsonSchemaCatalog>(JsonSchemaCatalog.ResourcePath);

			if (_catalog != null && _catalog.TryFind(type, out schema))
			{
				Views.Add(type, schema);
				return true;
			}

			error = $"There is no schema for {type} in this build. Mark the type with [JsonSchema], or with " +
			        "[assembly: JsonSchema(typeof(...))], and build again.";
			return false;
		}
#endif
	}
}
