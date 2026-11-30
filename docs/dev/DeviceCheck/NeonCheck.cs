using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Runtime;
using Unity.Collections;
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
		public byte[] Data;
		public JsonOperationError Code;
		public int Index;
		public ulong Metadata;
	}

	private void Start()
	{
		try
		{
			Run();
		}
		catch (Exception exception)
		{
			Debug.Log("NEONCHECK exception " + exception);
		}

		Application.Quit();
	}

	private static void Run()
	{
		var asset = Resources.Load<TextAsset>("neon_cases");
		Read(asset.bytes, out var schemaTexts, out var cases);

		Debug.Log($"NEONCHECK start: {cases.Count} cases, {schemaTexts.Count} schemas, " +
		          $"{SystemInfo.processorType}, {SystemInfo.operatingSystem}");

		var schemas = new List<NativeJsonSchema>();

		foreach (var text in schemaTexts)
			schemas.Add(Compile(text));

		var mismatches = 0;
		var started = Time.realtimeSinceStartup;

		foreach (var c in cases)
		{
			var actual = Validate(c, schemas);

			if (actual.ErrorCode == c.Code && actual.CharacterIndex == c.Index && actual.ErrorMetadata == c.Metadata)
				continue;

			if (mismatches++ < 40)
				Debug.Log($"NEONCHECK mismatch {c.Kind} ({c.Data.Length} bytes): expected {c.Code} at {c.Index} " +
				          $"(meta {c.Metadata}), got {actual.ErrorCode} at {actual.CharacterIndex} " +
				          $"(meta {actual.ErrorMetadata}); {Describe(c)}");
		}

		foreach (var schema in schemas)
			schema.Dispose();

		Debug.Log($"NEONCHECK done: {cases.Count} cases, {mismatches} mismatches, " +
		          $"{Time.realtimeSinceStartup - started:F1} s");
	}

	public static unsafe JsonOperationResult Validate(in Case c, List<NativeJsonSchema> schemas)
	{
		JsonOperationResult result;
		var view = c.Kind >= Kind.SchemaUtf8 ? schemas[c.Schema].AsView() : default;
		var context = c.Kind >= Kind.SchemaUtf8
			? JsonValidationContext.ForSchema(view, JsonValidationContext.DefaultMaxDepth, Allocator.Temp)
			: new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.Temp);

		fixed (byte* data = c.Data)
		{
			switch (c.Kind)
			{
				case Kind.StructuralUtf8:
					JsonValidator.ValidateUtf8(data, c.Data.Length, JsonValidationOptions.None, ref context, out result);
					break;
				case Kind.StructuralUtf16:
					JsonValidator.ValidateUtf16((ushort*)data, c.Data.Length / 2, JsonValidationOptions.None, ref context,
						out result);
					break;
				case Kind.SchemaUtf8:
					JsonValidator.ValidateSchemaUtf8(data, c.Data.Length, view, JsonValidationOptions.None, ref context,
						out result);
					break;
				default:
					JsonValidator.ValidateSchemaUtf16((ushort*)data, c.Data.Length / 2, view, JsonValidationOptions.None,
						ref context, out result);
					break;
			}
		}

		context.Dispose();
		return result;
	}

	public static NativeJsonSchema Compile(string text)
	{
		var bytes = Encoding.UTF8.GetBytes(text);

		// The schema compiler reads up to 8 bytes past the text
		using var buffer = new NativeArray<byte>(bytes.Length + 8, Allocator.TempJob);
		NativeArray<byte>.Copy(bytes, buffer, bytes.Length);

		using var nodes = new NativeList<RuntimeJsonSchemaNode>(0, Allocator.TempJob);
		using var properties = new NativeList<RuntimeJsonSchemaProperty>(0, Allocator.TempJob);
		using var anchors = new NativeHashMap<int, int>(0, Allocator.TempJob);

		return new NativeJsonSchema(buffer.GetSubArray(0, bytes.Length), nodes, properties, anchors, Allocator.Persistent);
	}

	private static string Describe(in Case c)
	{
		var text = c.Kind == Kind.StructuralUtf16 || c.Kind == Kind.SchemaUtf16
			? Encoding.Unicode.GetString(c.Data)
			: Encoding.UTF8.GetString(c.Data);

		return text.Length <= 160 ? text : text.Substring(0, 160) + "...";
	}

	#region File format

	public static byte[] Write(List<string> schemas, List<Case> cases)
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
			writer.Write(c.Data.Length);
			writer.Write(c.Data);
			writer.Write((ushort)c.Code);
			writer.Write(c.Index);
			writer.Write(c.Metadata);
		}

		writer.Flush();
		return stream.ToArray();
	}

	private static void Read(byte[] bytes, out List<string> schemas, out List<Case> cases)
	{
		using var reader = new BinaryReader(new MemoryStream(bytes));

		schemas = new List<string>();

		for (var i = reader.ReadInt32(); i > 0; i--)
			schemas.Add(reader.ReadString());

		cases = new List<Case>();

		for (var i = reader.ReadInt32(); i > 0; i--)
		{
			var c = new Case { Kind = (Kind)reader.ReadByte(), Schema = reader.ReadInt32() };
			c.Data = reader.ReadBytes(reader.ReadInt32());
			c.Code = (JsonOperationError)reader.ReadUInt16();
			c.Index = reader.ReadInt32();
			c.Metadata = reader.ReadUInt64();
			cases.Add(c);
		}
	}

	#endregion
}
