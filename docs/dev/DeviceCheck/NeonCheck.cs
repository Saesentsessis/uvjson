using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

/// <summary>
/// Device check for uvjson's NEON paths (scratch project only): validates the cases the Editor generated (with their
/// x64 AVX2 results) through the public API and logs every difference. Logcat tag Unity, lines start "NEONCHECK".
/// </summary>
public sealed class NeonCheck : MonoBehaviour
{
	public enum Kind : byte
	{
		StructuralUtf8,
		StructuralUtf16,
		SchemaUtf8,
		SchemaUtf16
	}

	public struct Case
	{
		public Kind Kind;
		public int Schema;
		public JsonValidationOptions Options;
		public byte[] Data;
		public JsonOperationError Code;
		public int Index;
		public ulong Metadata;
		public ushort TokenLength;
	}

	/// <summary>A schema's text, and what it compiles to: <see cref="CompileToSummary"/>.</summary>
	public struct SchemaCase
	{
		public byte[] Text;
		public string Expected;
	}

	private void Start()
	{
		try
		{
			Run();
			BakedCheck.Run();
			BatchCheck.Time();

			if (Resources.Load<TextAsset>("bench") != null)
				NeonBench.Run();
		}
		catch (Exception exception)
		{
			Debug.Log("NEONCHECK exception " + exception);
		}

		Application.Quit();
	}

	public static void Run()
	{
		var asset = Resources.Load<TextAsset>("neon_cases");
		Read(asset.bytes, out var schemaTexts, out var cases, out var schemaCases);

		Debug.Log($"NEONCHECK start: {cases.Count} cases, {schemaTexts.Count} schemas, " +
		          $"{SystemInfo.processorType}, {SystemInfo.operatingSystem}");

		CheckSchemas(schemaCases);

		var schemas = new List<NativeJsonSchema>();

		foreach (var text in schemaTexts)
			schemas.Add(Compile(text));

		var mismatches = 0;
		var started = Time.realtimeSinceStartup;

		foreach (var c in cases)
		{
			var actual = Validate(c, schemas);

			if (actual.ErrorCode == c.Code && actual.CharacterIndex == c.Index && actual.ErrorMetadata == c.Metadata &&
			    actual.TokenLength == c.TokenLength)
				continue;

			if (mismatches++ < 40)
				Debug.Log($"NEONCHECK mismatch {c.Kind} ({c.Data.Length} bytes): expected {c.Code} at {c.Index} " +
				          $"(meta {c.Metadata}, token {c.TokenLength}), got {actual.ErrorCode} at {actual.CharacterIndex} " +
				          $"(meta {actual.ErrorMetadata}, token {actual.TokenLength}); {Describe(c)}");
		}

		BatchCheck.Run(cases, schemas);

		foreach (var schema in schemas)
			schema.Dispose();

		Debug.Log($"NEONCHECK done: {cases.Count} cases, {mismatches} mismatches, " +
		          $"{Time.realtimeSinceStartup - started:F1} s");
	}

	private static void CheckSchemas(List<SchemaCase> cases)
	{
		var mismatches = 0;
		var started = Time.realtimeSinceStartup;

		foreach (var c in cases)
		{
			var actual = CompileToSummary(c.Text);

			if (actual == c.Expected)
				continue;

			if (mismatches++ < 20)
			{
				var text = Encoding.UTF8.GetString(c.Text);
				Debug.Log($"NEONCHECK schema mismatch: expected {c.Expected}, got {actual}; " +
				          (text.Length <= 300 ? text : text.Substring(0, 300) + "..."));
			}
		}

		Debug.Log($"NEONCHECK schemas: {cases.Count} compiled, {mismatches} mismatches, {Time.realtimeSinceStartup - started:F1} s");
	}

	/// <summary>The counts and a hash of every byte of the compiled schema, or the error's message.</summary>
	public static unsafe string CompileToSummary(byte[] text)
	{
		NativeJsonSchema schema;

		try
		{
			schema = Compile(text);
		}
		catch (InvalidDataException exception)
		{
			return exception.Message;
		}

		var hash = 14695981039346656037ul;
		Add(ref hash, schema.Nodes.GetUnsafeReadOnlyPtr(), schema.Nodes.Length * sizeof(RuntimeJsonSchemaNode));
		Add(ref hash, schema.Properties.GetUnsafeReadOnlyPtr(), schema.Properties.Length * sizeof(RuntimeJsonSchemaProperty));
		Add(ref hash, schema.Keys.GetUnsafeReadOnlyPtr(), schema.Keys.Length);

		var summary = $"{schema.Nodes.Length} nodes, {schema.Properties.Length} properties, {schema.Keys.Length} bytes of keys, {hash:X16}";
		schema.Dispose();
		return summary;
	}

	private static unsafe void Add(ref ulong hash, void* data, int length)
	{
		for (var i = 0; i < length; i++)
			hash = (hash ^ ((byte*)data)[i]) * 1099511628211ul;
	}

	public static unsafe JsonOperationResult Validate(in Case c, List<NativeJsonSchema> schemas)
	{
		JsonOperationResult result;
		var view = c.Kind >= Kind.SchemaUtf8 ? schemas[c.Schema].AsView() : default;
		var context = c.Kind >= Kind.SchemaUtf8
			? JsonValidationContext.ForSchema(view, JsonValidationContext.DefaultMaxDepth, Allocator.Persistent)
			: new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Persistent);

		fixed (byte* data = c.Data)
		{
			switch (c.Kind)
			{
				case Kind.StructuralUtf8:
					JsonValidator.ValidateUtf8(data, c.Data.Length, c.Options, ref context, out result);
					break;
				case Kind.StructuralUtf16:
					JsonValidator.ValidateUtf16((ushort*)data, c.Data.Length / 2, c.Options, ref context,
						out result);
					break;
				case Kind.SchemaUtf8:
					JsonValidator.ValidateSchemaUtf8(data, c.Data.Length, view, c.Options, ref context,
						out result);
					break;
				default:
					JsonValidator.ValidateSchemaUtf16((ushort*)data, c.Data.Length / 2, view, c.Options,
						ref context, out result);
					break;
			}
		}

		context.Dispose();
		return result;
	}

	public static NativeJsonSchema Compile(string text) => Compile(Encoding.UTF8.GetBytes(text));

	private static NativeJsonSchema Compile(byte[] bytes)
	{
		// The schema compiler reads up to 8 bytes past the text
		using var buffer = new NativeArray<byte>(bytes.Length + 8, Allocator.TempJob);
		NativeArray<byte>.Copy(bytes, buffer, bytes.Length);

		using var nodes = new NativeList<RuntimeJsonSchemaNode>(0, Allocator.TempJob);
		using var properties = new NativeList<RuntimeJsonSchemaProperty>(0, Allocator.TempJob);
		using var keys = new NativeList<byte>(0, Allocator.TempJob);
		using var anchors = new NativeHashMap<int, int>(0, Allocator.TempJob);

		return new NativeJsonSchema(buffer.GetSubArray(0, bytes.Length), nodes, properties, keys, anchors, Allocator.Persistent);
	}

	private static string Describe(in Case c)
	{
		var text = c.Kind == Kind.StructuralUtf16 || c.Kind == Kind.SchemaUtf16
			? Encoding.Unicode.GetString(c.Data)
			: Encoding.UTF8.GetString(c.Data);

		return text.Length <= 160 ? text : text.Substring(0, 160) + "...";
	}

	#region File format

	public static byte[] Write(List<string> schemas, List<Case> cases, List<SchemaCase> schemaCases)
	{
		using var stream = new MemoryStream();
		using var writer = new BinaryWriter(stream);

		writer.Write(schemas.Count);

		foreach (var schema in schemas)
			writer.Write(schema);

		writer.Write(cases.Count);

		foreach (var c in cases)
		{
			writer.Write((byte)c.Kind);
			writer.Write(c.Schema);
			writer.Write((uint)c.Options);
			writer.Write(c.Data.Length);
			writer.Write(c.Data);
			writer.Write((ushort)c.Code);
			writer.Write(c.Index);
			writer.Write(c.Metadata);
			writer.Write(c.TokenLength);
		}

		writer.Write(schemaCases.Count);

		foreach (var c in schemaCases)
		{
			writer.Write(c.Text.Length);
			writer.Write(c.Text);
			writer.Write(c.Expected);
		}

		writer.Flush();
		return stream.ToArray();
	}

	private static void Read(byte[] bytes, out List<string> schemas, out List<Case> cases, out List<SchemaCase> schemaCases)
	{
		using var reader = new BinaryReader(new MemoryStream(bytes));

		schemas = new List<string>();

		for (var i = reader.ReadInt32(); i > 0; i--)
			schemas.Add(reader.ReadString());

		cases = new List<Case>();

		for (var i = reader.ReadInt32(); i > 0; i--)
		{
			var c = new Case { Kind = (Kind)reader.ReadByte(), Schema = reader.ReadInt32(), Options = (JsonValidationOptions)reader.ReadUInt32() };
			c.Data = reader.ReadBytes(reader.ReadInt32());
			c.Code = (JsonOperationError)reader.ReadUInt16();
			c.Index = reader.ReadInt32();
			c.Metadata = reader.ReadUInt64();
			c.TokenLength = reader.ReadUInt16();
			cases.Add(c);
		}

		schemaCases = new List<SchemaCase>();

		for (var i = reader.ReadInt32(); i > 0; i--)
			schemaCases.Add(new SchemaCase { Text = reader.ReadBytes(reader.ReadInt32()), Expected = reader.ReadString() });
	}

	#endregion
}
