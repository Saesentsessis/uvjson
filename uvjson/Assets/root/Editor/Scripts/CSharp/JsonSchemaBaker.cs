using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Saesentsessis.Json.Schema.Authoring;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Compilation;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Saesentsessis.Editor.Json.Schema.CSharp
{
	/// <summary>Puts the schemas of all marked types into a player, as an asset that exists only during the build.</summary>
	internal sealed class JsonSchemaBaker : IPreprocessBuildWithReport, IPostprocessBuildWithReport
	{
		public const string Folder = "Assets/uvjson.Generated";

		private const string AssetPath = Folder + "/Resources/" + JsonSchemaCatalog.ResourcePath + ".asset";

		public int callbackOrder => 0;

		// Unity doesn't call OnPostprocessBuild after a build that failed, and the Editor may have been closed since
		[InitializeOnLoadMethod]
		private static void DeleteLeftovers()
		{
			if (Directory.Exists(Folder))
				EditorApplication.delayCall += DeleteAfterBuild;
		}

		private static void DeleteAfterBuild()
		{
			if (BuildPipeline.isBuildingPlayer)
				EditorApplication.delayCall += DeleteAfterBuild;
			else
				Delete();
		}

		public static void Delete()
		{
			if (Directory.Exists(Folder))
				AssetDatabase.DeleteAsset(Folder);
		}

		/// <summary>Writes the asset, unless there are no types.</summary>
		/// <exception cref="BuildFailedException">A type has no schema. The message has every error of all types.</exception>
		public static void Bake(List<Type> types)
		{
			Delete();

			var errors = new List<string>();
			var schemas = new SortedList<string, JsonSchemaDataBlob>(types.Count, StringComparer.Ordinal);

			foreach (var type in types)
			{
				if (JsonSchemaGenerator.TryWriteText(type, errors, out var text) && JsonSchemaGenerator.TryCompile(text, errors, out var blob))
				{
					blob.name = JsonUtilityTypeReader.NameOf(type);
					schemas.Add(JsonSchemaCatalog.NameOf(type), blob);
				}
			}

			if (errors.Count > 0)
			{
				foreach (var blob in schemas.Values)
					Object.DestroyImmediate(blob);

				throw new BuildFailedException($"[uvjson] No schema can be made from some of the types marked with [JsonSchema]:\n{string.Join("\n", errors)}");
			}

			if (schemas.Count > 0)
				WriteAsset(schemas);
		}

		private static void WriteAsset(SortedList<string, JsonSchemaDataBlob> schemas)
		{
			var names = new string[schemas.Count];
			var blobs = new JsonSchemaDataBlob[schemas.Count];
			schemas.Keys.CopyTo(names, 0);
			schemas.Values.CopyTo(blobs, 0);

			var catalog = ScriptableObject.CreateInstance<JsonSchemaCatalog>();
			catalog.Inject(names, blobs);

			// Its .meta files are made by the AssetDatabase, so that they go with the folder
			Directory.CreateDirectory(Path.GetDirectoryName(AssetPath)!);
			AssetDatabase.Refresh();
			AssetDatabase.CreateAsset(catalog, AssetPath);

			foreach (var blob in blobs)
				AssetDatabase.AddObjectToAsset(blob, catalog);

			AssetDatabase.SaveAssetIfDirty(catalog);
		}

		// Code that isn't in the player can't ask for a schema there
		private static List<Type> FindTypesInPlayer(BuildOptions options)
		{
			var hasTests = (options & BuildOptions.IncludeTestAssemblies) != 0;
			var editorOnly = new HashSet<string>();

			foreach (var assembly in CompilationPipeline.GetAssemblies(AssembliesType.Editor))
				editorOnly.Add(assembly.name);

			foreach (var assembly in CompilationPipeline.GetAssemblies(hasTests ? AssembliesType.Player : AssembliesType.PlayerWithoutTestAssemblies))
				editorOnly.Remove(assembly.name);

			return MarkedTypes.Find(assembly => editorOnly.Contains(assembly.GetName().Name) == false);
		}

		public void OnPreprocessBuild(BuildReport report)
		{
			Bake(FindTypesInPlayer(report.summary.options));

			// For a build that fails later on. It runs once the build is over
			EditorApplication.delayCall += DeleteAfterBuild;
		}

		public void OnPostprocessBuild(BuildReport report) => Delete();
	}
}
