using System;
using Saesentsessis.Json.Schema;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema
{
	[Serializable]
	public struct EditorSchemaDependency
	{
		public string alias;
		public LazyLoadReference<JsonSchemaDescriptor> target;
	}
}