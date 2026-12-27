using System;
using Saesentsessis.Json.Schema.Compiler;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema
{
	// Schemas from text, without an asset
	public partial struct NativeJsonSchema
	{
		/// <summary>
		/// Compiles the text of a <c>.uvjsonschema</c> file. The schema is yours: dispose it when nothing validates with it anymore.
		/// </summary>
		/// <param name="utf8">The text as UTF-8.</param>
		/// <param name="allocator">For the memory of the schema. Jobs need <see cref="Allocator.TempJob"/> or <see cref="Allocator.Persistent"/>.</param>
		/// <param name="schema">Not created if the text has an error.</param>
		/// <param name="result">What is wrong with the text, and where. <see cref="JsonOperationResult.ToString(ReadOnlySpan{byte}, bool)"/>
		/// with the same text gives a readable message.</param>
		/// <returns>Whether the text is a valid schema.</returns>
		/// <remarks>
		/// A <c>#ref</c> needs an <c>#anchor</c> in the same text, because there are no other files to look for it. Check the length of text from
		/// outside your game first: the time it takes grows with it.
		/// </remarks>
		public static unsafe bool TryCompile(ReadOnlySpan<byte> utf8, Allocator allocator, out NativeJsonSchema schema, out JsonOperationResult result)
		{
			fixed (byte* text = utf8)
				return TryCompile(text, utf8.Length, allocator, out schema, out result);
		}

		/// <inheritdoc cref="TryCompile(ReadOnlySpan{byte}, Allocator, out NativeJsonSchema, out JsonOperationResult)"/>
		/// <param name="utf16">The text, for example a <see cref="string"/>.</param>
		public static unsafe bool TryCompile(ReadOnlySpan<char> utf16, Allocator allocator, out NativeJsonSchema schema, out JsonOperationResult result)
		{
			schema = default;

			// The compiler reads UTF-8
			if (utf16.Length > int.MaxValue / SchemaTextEncoder.MaxBytesPerUnit)
			{
				JsonOperationResult.InvalidArguments(out result);
				return false;
			}

			fixed (char* text = utf16)
			{
				var utf8 = new UnsafeList<byte>(math.max(utf16.Length * SchemaTextEncoder.MaxBytesPerUnit, 1), Allocator.TempJob);

				try
				{
					SchemaTextEncoder.ToUtf8((ushort*)text, utf16.Length, utf8.Ptr, out utf8.m_length, out var loneSurrogate);

					if (loneSurrogate >= 0)
					{
						JsonOperationResult.LoneSurrogate(loneSurrogate, text[loneSurrogate], out result);
						result = result.WithToken(loneSurrogate, loneSurrogate, 1);
						return false;
					}

					if (TryCompile(utf8.Ptr, utf8.Length, allocator, out schema, out result))
						return true;

					result = SchemaTextEncoder.PositionInUtf16(result, utf8.Ptr, utf8.Length, (ushort*)text);
					return false;
				}
				finally
				{
					utf8.Dispose();
				}
			}
		}

		private static unsafe bool TryCompile(byte* text, int length, Allocator allocator, out NativeJsonSchema schema, out JsonOperationResult result)
		{
			schema = default;

			var start = default(Utf8CodeUnits).ByteOrderMarkUnits(text, length);

			// A property takes about 32 bytes of text, and there are fewer different nodes and objects
			var context = new ImportContext(math.max(length / 32, 8), math.max(length / 128, 4), Allocator.TempJob);

			try
			{
				Traverse(text + start, length - start, ref context);
				result = context.OperationResult.Value;

				if (result.ErrorCode != JsonOperationError.None)
				{
					result = result.MovedBy(start);
					return false;
				}

				var properties = context.Properties.AsArray();
				using var keys = SchemaTextCompactor.CompactKeys(properties, context.Keys.AsArray(), Allocator.TempJob);

				schema = new NativeJsonSchema(context.Nodes.AsArray(), in properties, in keys, allocator);
				return true;
			}
			finally
			{
				context.Dispose();
			}
		}
	}
}
