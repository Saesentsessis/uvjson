using System.Text;
using Saesentsessis.Editor.Json.Schema.CSharp;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema.Windows
{
	/// <summary>Commands for the schemas of C# types (<see cref="JsonSchemaAttribute"/>).</summary>
	public static class JsonSchemasMenu
	{
		private const string RebuildPath = "Tools/Saesentsessis/uvjson/Rebuild Schemas";

		/// <summary>
		/// Makes the schemas of all marked types again, for use in the Editor, and logs the types and every error. It writes no files: a build
		/// makes its own schemas.
		/// </summary>
		/// <returns>False if a type has an error, which would also stop a build.</returns>
		public static bool Rebuild()
		{
			var types = MarkedTypes.Find(null);
			var list = new StringBuilder();
			var errorCount = 0;

			foreach (var type in types)
			{
				var error = GeneratedSchemas.Update(type).Error;

				if (error == null)
				{
					list.Append('\n').Append(type);
					continue;
				}

				errorCount++;
				Debug.LogError("[uvjson] " + error);
			}

			if (types.Count == 0)
				Debug.Log("[uvjson] No type is marked with [JsonSchema].");
			else
				Debug.Log($"[uvjson] Rebuilt {types.Count - errorCount} of {types.Count} schemas from C# types.{list}");

			return errorCount == 0;
		}

		[MenuItem(RebuildPath)]
		private static void RebuildFromMenu() => Rebuild();
	}
}
