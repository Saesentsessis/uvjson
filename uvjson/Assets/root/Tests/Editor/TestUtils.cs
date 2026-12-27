using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema;
using Unity.Collections;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	public static class TestUtils
	{
		/// <summary>Compiles <c>.uvjsonschema</c> text without the importer. Dispose the result.</summary>
		public static NativeJsonSchema CompileSchema(string schemaText)
		{
			var utf8 = Encoding.UTF8.GetBytes(schemaText);

			if (NativeJsonSchema.TryCompile(utf8, Allocator.Persistent, out var schema, out var result))
				return schema;

			throw new InvalidDataException(result.ToString(utf8));
		}

		/// <summary>
		/// Absolute path of a file inside the package, from a path relative to the package root
		/// (e.g. "Tests/Editor/Test Data/whole_numbers.csv").
		/// </summary>
		/// <remarks>
		/// Works both where the package is installed (Packages/, file: or registry) and in the
		/// development project, where the package sources live in Assets/root and aren't a package.
		/// </remarks>
		public static string GetPackageFilePath(string relativePath) => Path.Combine(GetPackageRoot(), relativePath);

		/// <summary>
		/// Absolute path of a sample document or schema (e.g. "Data/Monkey.json"). They are next to the package in its repository and not part of it,
		/// so tests that need one are ignored elsewhere.
		/// </summary>
		public static string GetSamplePath(string relativePath)
		{
			var path = Path.GetFullPath(Path.Combine(GetPackageRoot(), "..", relativePath));

			if (File.Exists(path) == false)
				Assert.Ignore($"{relativePath} is only in the package's repository.");

			return path;
		}

		/// <summary>
		/// Ignores a test that draws a window. They depend on the Editor, the display and the graphics driver, so they only run with
		/// <c>UVJSON_WINDOW_TESTS=1</c>.
		/// </summary>
		public static void RequireWindows()
		{
			if (Environment.GetEnvironmentVariable("UVJSON_WINDOW_TESTS") != "1")
				Assert.Ignore("Set UVJSON_WINDOW_TESTS=1 to run the tests that draw windows.");

			if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
				Assert.Ignore("Windows need a graphics device.");
		}

		private static string GetPackageRoot()
		{
			var packageInfo = PackageInfo.FindForAssembly(typeof(TestUtils).Assembly);

			return packageInfo != null
				? packageInfo.resolvedPath
				: Path.Combine(Application.dataPath, "root");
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