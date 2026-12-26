using System;
using System.Collections.Generic;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Unity.Collections;
using UnityEditor;

namespace Saesentsessis.Editor.Json.Schema.CSharp
{
	/// <summary>The schemas that <see cref="JsonSchemas"/> returns in the Editor, each made when it is first asked for.</summary>
	/// <remarks>
	/// <see cref="JsonSchemas"/> finds this class by its name. The schemas are native memory and not assets, which Unity may disable, and
	/// with that free, when play mode starts or ends.
	/// </remarks>
	internal static class GeneratedSchemas
	{
#if UNITY_6000_0_OR_NEWER
		private const Allocator SchemaAllocator = Allocator.Domain;
#else
		private const Allocator SchemaAllocator = Allocator.Persistent;
#endif

		private static readonly Dictionary<Type, Entry> Entries = new();

		// Someone can still have a view of these, also a job
		private static readonly List<NativeJsonSchema> Replaced = new();

		static GeneratedSchemas()
		{
			JsonSchemas.Source = TryFind;

			// The memory of the schemas isn't Unity's to free on every version
			AssemblyReloadEvents.beforeAssemblyReload += DisposeAll;
			EditorApplication.quitting += DisposeAll;
		}

		private static bool TryFind(Type type, out JsonSchemaView schema, out string error)
		{
			schema = default;

			if (MarkedTypes.Contains(type) == false)
			{
				error = $"There is no schema for {type}. Mark the type with [JsonSchema], or with [assembly: JsonSchema(typeof(...))].";
				return false;
			}

			var entry = Get(type);
			error = entry.Error;

			if (error != null)
				return false;

			schema = entry.Schema.AsView();
			return true;
		}

		/// <summary>The schema of a type or its errors, made the first time. The type doesn't have to be marked.</summary>
		public static Entry Get(Type type) => Entries.TryGetValue(type, out var entry) ? entry : Update(type);

		/// <summary>Makes the schema again. One that comes out the same is kept.</summary>
		public static Entry Update(Type type)
		{
			var errors = new List<string>();
			var entry = new Entry();

			if (JsonSchemaGenerator.TryWriteText(type, errors, out entry.Text))
			{
				if (Entries.TryGetValue(type, out var current) && current.Schema.IsCreated)
				{
					if (current.Text == entry.Text)
						return current;

					Replaced.Add(current.Schema);
				}

				JsonSchemaGenerator.TryCompile(entry.Text, errors, SchemaAllocator, out entry.Schema);
			}

			if (errors.Count > 0)
				entry.Error = $"No schema can be made from {type}:\n{string.Join("\n", errors)}";

			Entries[type] = entry;
			return entry;
		}

		private static void DisposeAll()
		{
			foreach (var entry in Entries.Values)
				entry.Schema.Dispose();

			foreach (var schema in Replaced)
				schema.Dispose();

			Entries.Clear();
			Replaced.Clear();
		}

		internal struct Entry
		{
			public string Text;
			public NativeJsonSchema Schema;

			/// <summary>All problems, or null.</summary>
			public string Error;
		}
	}
}
