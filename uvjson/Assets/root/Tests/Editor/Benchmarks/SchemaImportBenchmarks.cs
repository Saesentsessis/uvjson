using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Compiler;
using Saesentsessis.Json.Schema.Utils;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// Time to import a schema, and how much of it is ours. Runs only with <c>UVJSON_BENCHMARK=1</c>;
	/// <c>UVJSON_BENCHMARK_OUT</c> names a file for the table.
	/// </summary>
	public class SchemaImportBenchmarks
	{
		private const string Path = "Assets/UvjsonSchemaImportBenchmark.uvjsonschema";
		private const string PlainPath = "Assets/UvjsonSchemaImportBenchmark.txt";

		[Test]
		public void Import()
		{
			if (Environment.GetEnvironmentVariable("UVJSON_BENCHMARK") != "1")
				Assert.Ignore("Set UVJSON_BENCHMARK=1 to run.");

			var table = new StringBuilder("| Schema | KB | Whole import | Same size as .txt | Tags | Keys | Compile | Copy + key tables | Compact keys | Key bytes |\n|---|---|---|---|---|---|---|---|---|---|\n");

			try
			{
				Measure(table, "bool", "#bool");
				Measure(table, "example", File.ReadAllText(TestUtils.GetSamplePath("Data/Example.uvjsonschema")));
				Measure(table, "200 records of 8", Records(200, 8));
				Measure(table, "5000 records of 8", Records(5000, 8));
				Measure(table, "one object of 5000", Records(1, 5000));
				Measure(table, "3000 anchors", Anchors(3000));
			}
			finally
			{
				AssetDatabase.DeleteAsset(Path);
			}

			UnityEngine.Debug.Log(table.ToString());
			var file = Environment.GetEnvironmentVariable("UVJSON_BENCHMARK_OUT");

			if (string.IsNullOrEmpty(file) == false)
				File.WriteAllText(file, table.ToString());
		}

		private static string Records(int count, int keys)
		{
			var text = new StringBuilder("{\n");

			for (var i = 0; i < count; i++)
			{
				text.Append($"\t\"record_{i}\": {{\n");

				for (var k = 0; k < keys; k++)
					text.Append($"\t\t\"field_{k}_{i % 50}\": #number(min: 0, max: {i * keys + k + 1}){(k == keys - 1 ? "" : ",")}\n");

				text.Append(i == count - 1 ? "\t}\n" : "\t},\n");
			}

			return text.Append('}').ToString();
		}

		private static string Anchors(int count)
		{
			return "{\n" + string.Join(",\n", Enumerable.Range(0, count).Select(i =>
				$"\t\"a{i}\": #anchor(Type{i}) {{ \"k{i}\": #number }},\n\t\"r{i}\": #ref(Type{i})")) + "\n}";
		}

		private static unsafe void Measure(StringBuilder table, string name, string text)
		{
			var bytes = Encoding.UTF8.GetBytes(text);
			File.WriteAllBytes(Path, bytes);

			var import = Best(7, () => AssetDatabase.ImportAsset(Path, ImportAssetOptions.ForceUpdate));
			Assert.IsNotNull(AssetDatabase.LoadMainAssetAtPath(Path));

			// What Unity needs for any file
			File.WriteAllBytes(PlainPath, bytes);
			var plain = Best(7, () => AssetDatabase.ImportAsset(PlainPath, ImportAssetOptions.ForceUpdate));
			AssetDatabase.DeleteAsset(PlainPath);

			using var data = new NativeArray<byte>(bytes.Length + 8, Allocator.TempJob);
			NativeArray<byte>.Copy(bytes, data, bytes.Length);
			var view = data.GetSubArray(0, bytes.Length);

			var tags = Best(15, () =>
			{
				using var references = new UnsafeList<RangeInt>(16384, Allocator.Temp);
				var a = references;
				var b = new UnsafeList<RangeInt>(16384, Allocator.Temp);
				JsonUtils.ExtractTags(view, ref a, ref b);
				b.Dispose();
			});

			var keys = Best(15, () =>
			{
				var ranges = new UnsafeList<RangeInt>(16, Allocator.Temp);
				JsonUtils.ExtractProperties(view, ref ranges);
				ranges.Dispose();
			});

			NativeJsonSchema.ImportContext context = default;
			var compile = Best(15, () =>
			{
				if (context.Nodes.IsCreated)
					context.Dispose();

				context = new NativeJsonSchema.ImportContext(32, 256, Allocator.TempJob);
				NativeJsonSchema.Traverse(view, ref context);
			});

			var copy = Best(15, () =>
			{
				using var schema = new NativeJsonSchema(context.Nodes.AsArray(), context.Properties.AsArray(),
					context.Keys.AsArray(), Allocator.TempJob);
			});

			var compactedBytes = 0;
			var compact = Best(7, () =>
			{
				using var properties = new NativeArray<RuntimeJsonSchemaProperty>(context.Properties.AsArray(), Allocator.TempJob);
				using var compacted = SchemaTextCompactor.CompactKeys(properties, context.Keys.AsArray(), Allocator.TempJob);
				compactedBytes = compacted.Length;
			});

			var keyBytes = context.Keys.Length;
			context.Dispose();
			table.Append(FormattableString.Invariant(
				$"| {name} | {bytes.Length / 1024.0:0.#} | {import:0.00} ms | {plain:0.00} ms | {tags:0.000} | {keys:0.000} | {compile:0.000} | {copy:0.000} | {compact:0.000} | {keyBytes} -> {compactedBytes} |\n"));
		}

		private static double Best(int runs, Action action)
		{
			action();
			var best = double.MaxValue;

			for (var i = 0; i < runs; i++)
			{
				var watch = Stopwatch.StartNew();
				action();
				best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
			}

			return best;
		}
	}
}
