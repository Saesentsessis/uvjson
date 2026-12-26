using System;
using Saesentsessis.Json.Schema.Authoring;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema.Importing
{
	[Serializable]
	internal struct EditorSchemaDependency
	{
		public string alias;
		public LazyLoadReference<JsonSchemaDescriptor> target;
	}
}