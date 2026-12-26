using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Tests.Editor.Json.Schema;

namespace Saesentsessis.Tests.Json.Schema.Rules
{
	/// <summary>A schema asset that is made from text.</summary>
	internal sealed class TextSchema : JsonSchemaDescriptor
	{
		private NativeJsonSchema _schema;

		public static TextSchema Create(string text)
		{
			var result = CreateInstance<TextSchema>();
			result._schema = TestUtils.CompileSchema(text);

			return result;
		}

		public override bool IsRuntimeSchemaCreated => _schema.IsCreated;

		public override ref readonly NativeJsonSchema RuntimeSchema => ref _schema;

		private void OnDestroy()
		{
			_schema.Dispose();
		}
	}
}
