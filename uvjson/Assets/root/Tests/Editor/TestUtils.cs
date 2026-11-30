using System.IO;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Runtime;
using Unity.Collections;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	public static class TestUtils
	{
		// The schema compiler reads in 8-byte blocks; the importer pads its buffer the same way.
		private const int SchemaPadding = 8;

		/// <summary>Compiles <c>.uvjsonschema</c> text without the importer. Dispose the result.</summary>
		public static NativeJsonSchema CompileSchema(string schemaText)
		{
			var bytes = Encoding.UTF8.GetBytes(schemaText);

			// TempJob, not Temp: the compiler runs these through a job.
			using var buffer = new NativeArray<byte>(bytes.Length + SchemaPadding, Allocator.TempJob);
			NativeArray<byte>.Copy(bytes, buffer, bytes.Length);

			using var externalNodes = new NativeList<RuntimeJsonSchemaNode>(0, Allocator.TempJob);
			using var externalProperties = new NativeList<RuntimeJsonSchemaProperty>(0, Allocator.TempJob);
			using var externalAnchors = new NativeHashMap<int, int>(0, Allocator.TempJob);

			return new NativeJsonSchema(buffer.GetSubArray(0, bytes.Length), externalNodes, externalProperties,
				externalAnchors, Allocator.Persistent);
		}

		/// <summary>
		/// Absolute path of a file inside the package, from a path relative to the package root
		/// (e.g. "Tests/Editor/Test Data/whole_numbers.csv").
		/// </summary>
		/// <remarks>
		/// Works both where the package is installed (Packages/, file: or registry) and in the
		/// development project, where the package sources live in Assets/root and aren't a package.
		/// </remarks>
		public static string GetPackageFilePath(string relativePath)
		{
			var packageInfo = PackageInfo.FindForAssembly(typeof(TestUtils).Assembly);
			var packageRoot = packageInfo != null
				? packageInfo.resolvedPath
				: Path.Combine(Application.dataPath, "root");

			return Path.Combine(packageRoot, relativePath);
		}

		public static MemoryBuffer<byte> FileOpenRead(string path, int alignment = JobsUtility.CacheLineSize, Allocator allocator = Allocator.TempJob)
		{
			Assert.That(File.Exists(path), $"File.Exists({path}) is false.");
			Assert.That(Path.GetExtension(path) != "json", $"Path.GetExtension({path}) is not a json file.");
			
			using var stream = File.OpenRead(path);
			
			Assert.LessOrEqual(stream.Length, int.MaxValue, $"File at \'{path}\' is too long ({stream.Length} bytes). Max supported length is {int.MaxValue}.");

			var padding = (int)(stream.Length % alignment);
			var utf8Buffer = new MemoryBuffer<byte>((int)stream.Length, alignment, padding, allocator);
			
			try
			{
				var bytesRead = 0L;
				var utf8Span = utf8Buffer.AsSpan();

				while (bytesRead < stream.Length)
				{
					var byteCount = stream.Read(utf8Span);

					if (byteCount == 0)
						break;

					bytesRead += byteCount;
					utf8Span = utf8Span[byteCount..];
				}
			}
			catch
			{
				utf8Buffer.Dispose();
				throw;
			}

			return utf8Buffer;
		}
	}
}