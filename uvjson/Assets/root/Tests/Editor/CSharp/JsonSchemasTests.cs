using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Saesentsessis.Editor.Json.Schema.CSharp;
using Saesentsessis.Editor.Json.Schema.Windows;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.TestTools;

namespace Saesentsessis.Tests.Editor.Json.Schema.CSharp
{
	/// <summary>Getting the schemas of marked types in the Editor, rebuilding them, and the asset that a build puts into the player.</summary>
	public class JsonSchemasTests
	{
		private const string Json =
			"{\"version\":1,\"discountPercent\":5,\"currency\":\"EUR\",\"items\":[{\"id\":\"a\",\"price\":1.5}]}";

		[TearDown]
		public void DeleteAsset() => JsonSchemaBaker.Delete();

		[Test]
		public unsafe void MarkedType_HasOneSchema()
		{
			var schema = JsonSchemas.For<TestTypes.ShopConfig>();

			AssertValidates(schema);
			Assert.IsTrue(JsonSchemas.TryGet(typeof(TestTypes.ShopConfig), out var again));
			Assert.IsTrue(schema.Nodes == again.Nodes);
		}

		[Test]
		public void TypeMarkedOnTheAssembly_HasASchema()
		{
			var schema = JsonSchemas.For(typeof(TestTypes.Document<TestTypes.ShopConfig>));

			Assert.AreEqual(JsonOperationError.None, Validate(schema, $"{{\"configVersion\":\"1\",\"data\":{Json}}}"));
			Assert.AreEqual(JsonOperationError.MissingRequiredFields, Validate(schema, Json));
		}

		[Test]
		public void OtherType_HasNone()
		{
			Assert.IsFalse(JsonSchemas.TryGet(typeof(TestTypes.Document<int>), out var schema));
			Assert.IsFalse(schema.IsCreated);

			var exception = Assert.Throws<InvalidOperationException>(() => JsonSchemas.For<TestTypes.Document<int>>());
			StringAssert.Contains("[assembly: JsonSchema(typeof(...))]", exception.Message);

			Assert.Throws<ArgumentNullException>(() => JsonSchemas.For(null));
			Assert.Throws<ArgumentNullException>(() => JsonSchemas.TryGet(null, out _));
		}

		[Test]
		public unsafe void Rebuild_KeepsSchemasThatDidNotChange()
		{
			var before = JsonSchemas.For<TestTypes.ShopConfig>();

			LogAssert.Expect(LogType.Log, new Regex(@"^\[uvjson\] Rebuilt (\d+) of \1 schemas from C# types\.[\s\S]*TestTypes\+ShopConfig"));
			Assert.IsTrue(JsonSchemasMenu.Rebuild());

			Assert.IsTrue(before.Nodes == JsonSchemas.For<TestTypes.ShopConfig>().Nodes);
			AssertValidates(before);
		}

		[Test]
		public void MarkedTypes_AreFoundOnce()
		{
			var types = MarkedTypes.Find(assembly => assembly == typeof(TestTypes).Assembly);

			CollectionAssert.AreEquivalent(new[] { typeof(TestTypes.ShopConfig), typeof(TestTypes.Document<TestTypes.ShopConfig>) }, types);
			CollectionAssert.IsEmpty(MarkedTypes.Find(_ => false));
		}

		[Test]
		public void Bake_WritesAnAssetThatPlayersFind()
		{
			var types = new List<Type> { typeof(TestTypes.ShopConfig), typeof(TestTypes.Document<TestTypes.ShopConfig>), typeof(TestTypes.Tree) };
			JsonSchemaBaker.Bake(types);

			var catalog = Resources.Load<JsonSchemaCatalog>(JsonSchemaCatalog.ResourcePath);
			Assert.IsTrue(catalog != null);
			Assert.IsTrue(catalog.TryFind(typeof(TestTypes.ShopConfig), out var schema));
			AssertValidates(schema);

			foreach (var type in types)
				Assert.IsTrue(catalog.TryFind(type, out _), type.ToString());

			Assert.IsFalse(catalog.TryFind(typeof(TestTypes.Document<int>), out _));

			JsonSchemaBaker.Delete();
			Assert.IsFalse(Directory.Exists(JsonSchemaBaker.Folder));
			Assert.IsFalse(File.Exists(JsonSchemaBaker.Folder + ".meta"));
		}

		[Test]
		public void Bake_WithoutTypes_WritesNothing()
		{
			JsonSchemaBaker.Bake(new List<Type>());

			Assert.IsFalse(Directory.Exists(JsonSchemaBaker.Folder));
		}

		[Test]
		public void Bake_WithBadTypes_StopsTheBuildWithAllErrors()
		{
			var exception = Assert.Throws<BuildFailedException>(() => JsonSchemaBaker.Bake(new List<Type>
			{
				typeof(TestTypes.ShopConfig), typeof(BadTypes.Self), typeof(BadTypes.Nested)
			}));

			StringAssert.Contains("Self.self: ", exception.Message);
			StringAssert.Contains("Nested.holders[].date: ", exception.Message);
			Assert.IsFalse(Directory.Exists(JsonSchemaBaker.Folder));
		}

		[Test]
		public void Names_AreTheSameInAPlayer()
		{
			const string tests = "@Saesentsessis.Json.Schema.Editor.Tests";
			const string prefix = "Saesentsessis.Tests.Editor.Json.Schema.CSharp.TestTypes+";

			Assert.AreEqual($"{prefix}Point{tests}", JsonSchemaCatalog.NameOf(typeof(TestTypes.Point)));
			Assert.AreEqual($"{prefix}Document`1<System.Collections.Generic.List`1<System.String>>{tests}",
				JsonSchemaCatalog.NameOf(typeof(TestTypes.Document<List<string>>)));
			Assert.AreEqual($"{prefix}Document`1<{prefix}Point{tests}[]>{tests}", JsonSchemaCatalog.NameOf(typeof(TestTypes.Document<TestTypes.Point[]>)));
			Assert.AreEqual("System.Int32[,]", JsonSchemaCatalog.NameOf(typeof(int[,])));
		}

		private static void AssertValidates(in JsonSchemaView schema)
		{
			Assert.AreEqual(JsonOperationError.None, Validate(schema, Json));
			Assert.AreEqual(JsonOperationError.WholeNumberIsTooLarge, Validate(schema, Json.Replace(":5,", ":101,")));
			Assert.AreEqual(JsonOperationError.MissingRequiredFields, Validate(schema, Json.Replace("price", "prize")));
		}

		private static JsonOperationError Validate(in JsonSchemaView schema, string json)
		{
			var context = JsonValidationContext.ForSchema(schema, 64, Allocator.Persistent);
			JsonValidator.ValidateSchemaUtf16(json, schema, JsonValidationOptions.None, ref context, out var result);
			context.Dispose();

			return result.ErrorCode;
		}
	}
}
