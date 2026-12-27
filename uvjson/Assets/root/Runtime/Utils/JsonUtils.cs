using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Compiler;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Saesentsessis.Json.Schema.Validation.Core.Structure;
using Unity.Burst;
using Unity.Burst.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Utils
{
	[BurstCompile]
	internal static class JsonUtils
	{
		internal const string TypeColor = "<color=yellow>";
		internal const string InfoColor = "<color=#ccffee>";
		internal const string ColorEndingString = "</color>";

		/// <summary>Of brackets, by depth.</summary>
		internal static readonly string[] ColorStrings =
		{
			"<color=#ff00c1>",
			"<color=#0affc2>",
			"<color=#ffa10a>",
			"<color=#ff600a>",
			"<color=#f50062>"
		};

		#region Extract Data
		
		internal static unsafe void ExtractTags(NativeArray<byte> utf8String, ref UnsafeList<RangeInt> refRanges,
			ref UnsafeList<RangeInt> anchorRanges)
		{
			var dataPtr = utf8String.GetUnsafeReadOnlyPtr();
			
			ExtractTagsInternal((byte*)dataPtr, utf8String.Length, ref refRanges, ref anchorRanges);
		}
		
		internal static unsafe void ExtractTags(ReadOnlySpan<byte> utf8String, ref UnsafeList<RangeInt> refRanges, ref UnsafeList<RangeInt> anchorRanges)
		{
			fixed (byte* dataPtr = utf8String)
				ExtractTagsInternal(dataPtr, utf8String.Length, ref refRanges, ref anchorRanges);
		}

		[BurstCompile(DisableSafetyChecks = true)]
		internal static unsafe void ExtractTagsInternal(byte* dataPtr, int length,
		    ref UnsafeList<RangeInt> refRanges, ref UnsafeList<RangeInt> anchorRanges)
		{
			var tail = stackalloc byte[JsonBlockReader<Utf8CodeUnits>.TailBufferBytes];
			var reader = new JsonBlockReader<Utf8CodeUnits>(dataPtr, length, tail);
			var scanner = default(JsonStructuralScanner);
			var end = dataPtr + length;
			var current = dataPtr;
			var refCount = refRanges.Length;
			var anchorCount = anchorRanges.Length;

			for (var start = dataPtr; reader.TryNext(out var block, out _); start += JsonBlockReader<Utf8CodeUnits>.BlockUnits)
			{
				SchemaTagClassifier.Classify(block, out var hashes, out var quotes, out var backslashes);
				var inString = scanner.NextInString(quotes, backslashes, out _, out _);

				// One outside of strings escapes nothing, but the scanner takes it for an escape
				if (Hint.Unlikely((backslashes & ~inString) != 0))
				{
					refRanges.Length = refCount;
					anchorRanges.Length = anchorCount;
					ExtractTagsAfter(dataPtr, dataPtr, end, ref refRanges, ref anchorRanges);
					return;
				}

				// A key can hold anything, also what reads like a tag
				for (hashes &= ~inString; hashes != 0; hashes &= hashes - 1)
				{
					var hash = start + math.tzcnt(hashes);

					// Inside the name of the tag before
					if (hash < current)
						continue;

					current = ReadTag(dataPtr, hash, end, ref refRanges, ref anchorRanges);

					// Quotes that open no string: the blocks can't tell strings from the rest any more
					if (Hint.Unlikely(current > hash + 1 && HasQuoteOrBackslash(hash, current)))
					{
						ExtractTagsAfter(dataPtr, current, end, ref refRanges, ref anchorRanges);
						return;
					}
				}
			}
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static unsafe void ExtractTagsAfter(byte* dataPtr, byte* current, byte* end,
			ref UnsafeList<RangeInt> refRanges, ref UnsafeList<RangeInt> anchorRanges)
		{
			for (current = SkipTo(current, end, (byte)'"', (byte)'#'); current < end;
			     current = SkipTo(current, end, (byte)'"', (byte)'#'))
			{
				if (*current == '"')
					current = SkipKeyText(current, end) + 1;
				else
					current = ReadTag(dataPtr, current, end, ref refRanges, ref anchorRanges);
			}
		}

		// Adds the name of a #ref or #anchor. Returns where to go on: after the name, or after the '#' of anything else
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static unsafe byte* ReadTag(byte* dataPtr, byte* hash, byte* end, ref UnsafeList<RangeInt> refRanges,
			ref UnsafeList<RangeInt> anchorRanges)
		{
			// Little-endian hex representations of the target strings
			const uint RefMagic = 0x66657223;           // "#ref"
			const ulong AnchorMagic = 0x28726F68636E6123; // "#anchor("

			var isRef = end - hash > 5 && *(uint*)hash == RefMagic && hash[4] == '(';
			var isAnchor = end - hash > 8 && *(ulong*)hash == AnchorMagic;

			if (isRef == false && isAnchor == false)
				return hash + 1;

			var name = hash + (isRef ? 5 : 8);
			var nameEnd = name;

			while (nameEnd < end && *nameEnd != ')')
				nameEnd++;

			// Never closed: the compiler reports it
			if (nameEnd == end)
				return end;

			var range = new RangeInt((int)(name - dataPtr), (int)(nameEnd - name));

			if (isRef)
				refRanges.Add(range);
			else
				anchorRanges.Add(range);

			return nameEnd + 1;
		}

		private static unsafe bool HasQuoteOrBackslash(byte* start, byte* end)
		{
			return SkipTo(start, end, (byte)'"', (byte)'\\') < end;
		}

		// The closing quote of the string that opens at "current", or the end
		private static unsafe byte* SkipKeyText(byte* current, byte* end)
		{
			for (current = SkipTo(current + 1, end, (byte)'"', (byte)'\\'); current < end && *current == '\\';)
				current = SkipTo(current + 2, end, (byte)'"', (byte)'\\');

			return current;
		}

		// The next of two characters, or the end (or past it, if "current" is)
		private static unsafe byte* SkipTo(byte* current, byte* end, byte first, byte second)
		{
			for (; end - current >= 8; current += 8)
			{
				var chunk = *(ulong*)current;
				var found = NarrowText.BytesEqualTo(chunk, first) | NarrowText.BytesEqualTo(chunk, second);

				if (found != 0)
					return current + (math.tzcnt(found) >> 3);
			}

			while (current < end && *current != first && *current != second)
				current++;

			return current;
		}

		internal static unsafe void ExtractProperties(NativeArray<byte> utf8String, ref UnsafeList<RangeInt> ranges)
		{
			var dataPtr = utf8String.GetUnsafeReadOnlyPtr();
			
			ExtractPropertiesInternal((byte*)dataPtr, utf8String.Length, ref ranges);
		}

		internal static unsafe void ExtractProperties(ReadOnlySpan<byte> utf8String, ref UnsafeList<RangeInt> ranges)
		{
			fixed (byte* dataPtr = utf8String)
				ExtractPropertiesInternal(dataPtr, utf8String.Length, ref ranges);
		}

		[BurstCompile(DisableSafetyChecks = true)]
		internal static unsafe void ExtractPropertiesInternal(byte* dataPtr, int length, ref UnsafeList<RangeInt> ranges)
		{
			// '\"'(0x22), '\"'(0x22), '\"'(0x22), '\"'(0x22), '\"'(0x22), '\"'(0x22), '\"'(0x22), '\"'(0x22)
			const ulong QuotesMagic = 0x2222_2222_2222_2222;
			// '\\'(0x5C), '\\'(0x5C), '\\'(0x5C), '\\'(0x5C), '\\'(0x5C), '\\'(0x5C), '\\'(0x5C), '\\'(0x5C)
			const ulong EscapeMagic = 0x5C5C_5C5C_5C5C_5C5C;
			
			// Zero-byte detection constants for 8-bit lanes
			const ulong MagicLow  = 0x0101_0101_0101_0101;
			const ulong MagicHigh = 0x8080_8080_8080_8080;

			const ulong WhitespaceMagic = 0x100002600L;

			byte* current = dataPtr;
			byte* end = dataPtr + length;
			byte* safeEnd = end - 8;

			while (current < end)
		    {
			    // Looking for opening quote
		        while (current <= safeEnd)
		        {
		            var chunk = *(ulong*)current;
		            var xor = chunk ^ QuotesMagic;
		            var match = (xor - MagicLow) & ~xor & MagicHigh;

		            if (match != 0)
		            {
		                current += math.tzcnt(match) >> 3;
		                break;
		            }
		            
		            current += 8;
		        }

		        // Scalar fallback (hit if quote is in the last 7 bytes, or SWAR broke)
		        while (current < end && *current != '\"')
			        current++;

		        // EOF check
		        if (current >= end)
			        break; 

		        current++; // Skip opening quote
		        byte* propertyStart = current;

		        // Looking for closing quote
		        while (current <= safeEnd)
		        {
		            var chunk = *(ulong*)current;
		            
		            var qXor = chunk ^ QuotesMagic;
		            var eXor = chunk ^ EscapeMagic;

		            var hasQuote  = (qXor - MagicLow) & ~qXor & MagicHigh;
		            var hasEscape = (eXor - MagicLow) & ~eXor & MagicHigh;
		            
		            var match = hasQuote | hasEscape;

		            if (match != 0)
		            {
		                current += math.tzcnt(match) >> 3;

		                // Closing quote found
		                if (*current == '\"')
			                break; 

		                // Hit an escape character '\'. Skip slash and escaped character.
		                current += 2;
		                continue;
		            }
		            
		            current += 8;
		        }

		        // Scalar fallback
		        while (current < end && *current != '\"')
		        {
			        // Skip escaped char
		            if (*current == '\\')
			            current++;
		            
		            current++;
		        }

		        // Unclosed string, safely terminate
		        if (current >= end)
			        break; 

		        var propertyLength = (int)(current - propertyStart);
		        current++; // Skip closing quote
		        
		        // Skip whitespace characters
		        while (current < end)
		        {
		            byte c = *current;
		            
		            // 0x100002600L evaluates to true ONLY for Space, \r, \n, and \t
		            if (c <= 32 && ((WhitespaceMagic >> c) & 1) != 0)
		            {
		                current++;
		                continue;
		            }
		            
		            break;
		        }

		        // Validate colon
		        if (current >= end || *current != ':')
			        continue;
		        
		        var startIndex = (int)(propertyStart - dataPtr);
		        ranges.Add(new RangeInt(startIndex, propertyLength));
		        current++; // Skip colon
		    }
		}
		
		#endregion

		#region From Schema

		#region Unmanaged
		
		public static string SchemaToString(in NativeJsonSchema schema, in NativeJsonSchemaSymbols symbols)
		{
			if (schema.IsCreated == false || schema.Nodes.Length == 0)
				return "<color=red><Empty Schema></color>";
			
			var writer = new JsonWriter(new StringBuilder());

			var nodes = schema.Nodes;
			var properties = schema.Properties;
			var keys = schema.Keys;
			
			var referenceCounts = new NativeArray<int>(nodes.Length, Allocator.Temp);
			var visited = new NativeBitArray(nodes.Length, Allocator.Temp);

			try
			{
				CountReferences(in nodes, in properties, ref referenceCounts);

				var context = new FromSchemaContext();
				Step(ref writer, nodes.Length - 1, in nodes, in properties, in keys, ref visited, ref referenceCounts,
					in symbols, ref context);
			}
			finally
			{
				referenceCounts.Dispose();
				visited.Dispose();	
			}
			
			writer.Trim();
			
			return writer.ToString();
		}

		private static void Step(ref JsonWriter writer, int nodeIndex,
			in NativeArray<RuntimeJsonSchemaNode>.ReadOnly nodes,
			in NativeArray<RuntimeJsonSchemaProperty>.ReadOnly properties,
			in NativeArray<byte>.ReadOnly keys,
			ref NativeBitArray visited,
			ref NativeArray<int> referenceCounts,
			in NativeJsonSchemaSymbols symbols,
			ref FromSchemaContext context)
		{
			var node = nodes[nodeIndex];

			if (referenceCounts[nodeIndex] > 1 && node.Type is JsonSchemaType.Object or JsonSchemaType.Array)
			{
				if (visited.IsSet(nodeIndex))
				{
					writer.Append("<color=yellow>#ref(");

					AppendReferenceName(ref writer, nodeIndex, in symbols);

					writer.AppendRaw(")</color>");
				
					if (context.IsCommaRequired)
						writer.AppendRaw(',');
				
					writer.AppendLine();
					return;
				}
				
				visited.Set(nodeIndex, true);
				
				writer.Append("<color=yellow>#anchor(");

				AppendReferenceName(ref writer, nodeIndex, in symbols);

				writer.AppendRaw(")</color> ");
			}
			
			if (node.IsNullable)
			{
				writer.Append(InfoColor);
				writer.AppendRaw("#nullable</color> ");
			}

			switch (node.Type)
			{
				case JsonSchemaType.Object:
					if (node.AllowAdditionalProperties)
					{
						writer.Append(InfoColor);
						writer.AppendRaw("#flexible</color> ");
					}
					
					writer.Append(ColorStrings[context.Depth % ColorStrings.Length]);
					writer.AppendRaw('{');
					writer.AppendRaw(ColorEndingString);
					writer.IncrementIndent();
					writer.AppendLine();
					
					var nestedContext = new FromSchemaContext
					{
						Depth = context.Depth + 1
					};

					var start = node.PropertiesStartIndex;
					var end = math.min(node.PropertiesStartIndex + node.RequiredPropertiesCount, properties.Length);
					nestedContext.LastIndex = end + node.OptionalPropertiesCount - 1;
					for (var propertyIndex = start; propertyIndex < end; propertyIndex++)
					{
						var property = properties[propertyIndex];
						writer.Append('\"');
						
						AppendKey(ref writer, property, in keys);
						
						writer.Append("\": ");

						nestedContext.Index = propertyIndex;

						Step(ref writer, property.NodeIndex, in nodes, in properties, in keys, ref visited, ref referenceCounts, in symbols, ref nestedContext);
					}

					start = end;
					end = math.min(start + node.OptionalPropertiesCount, properties.Length);
					nestedContext.LastIndex = end - 1;
					for (var propertyIndex = start; propertyIndex < end; propertyIndex++)
					{
						var property = properties[propertyIndex];
						writer.Append(InfoColor);
						writer.AppendRaw("#optional</color> \"");

						AppendKey(ref writer, property, in keys);
						
						writer.Append("\": ");

						nestedContext.Index = propertyIndex;

						Step(ref writer, property.NodeIndex, in nodes, in properties, in keys, ref visited, ref referenceCounts, in symbols, ref nestedContext);
					}

					writer.DecrementIndent();
					writer.Append(ColorStrings[context.Depth % ColorStrings.Length]);
					writer.AppendRaw('}');
					writer.AppendRaw(ColorEndingString);
					break;
				case JsonSchemaType.Array:
					if (node.EnforceUniqueElements)
						AppendUnique(ref writer, node, in nodes, in properties, in keys);
					
					writer.Append(ColorStrings[context.Depth % ColorStrings.Length]);
					writer.AppendRaw('[');
					writer.AppendRaw(ColorEndingString);
					writer.IncrementIndent();
					writer.AppendLine();

					// Its own context: a comma after the array doesn't belong to the element
					var elementContext = new FromSchemaContext { Depth = context.Depth + 1 };
					Step(ref writer, node.ArrayElementSchemaIndex, in nodes, in properties, in keys, ref visited, ref referenceCounts, in symbols, ref elementContext);
					
					writer.DecrementIndent();
					writer.Append(ColorStrings[context.Depth % ColorStrings.Length]);
					writer.AppendRaw(']');
					writer.AppendRaw(ColorEndingString);
					break;
				case JsonSchemaType.String:
					AppendString(ref writer, node);
					break;
				case JsonSchemaType.Number:
					AppendNumber(ref writer, node);
					break;
				case JsonSchemaType.Boolean:
					writer.Append("<color=yellow>#bool</color>");
					break;
				default:
					writer.Append("<color=yellow>#any</color>");
					break;
			}

			if (context.IsCommaRequired)
				writer.AppendRaw(',');

			writer.AppendLine();
		}
		
		private static void AppendReferenceName(ref JsonWriter writer, int nodeIndex,
			in NativeJsonSchemaSymbols symbols)
		{
			if (symbols.NodeToRangeMap.TryGetValue(nodeIndex, out var anchorNameRange) == false)
			{
				writer.AppendRaw("Anchor_");
				writer.AppendRaw(nodeIndex);
				return;
			}

			var bytes = symbols.Get(anchorNameRange);

			using var nameArray = new NativeArray<char>(bytes.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
			var length = Encoding.UTF8.GetDecoder().GetChars(bytes, nameArray.AsSpan(), false);
							
			for (int i = 0; i < length; i++)
				writer.AppendRaw(nameArray[i]);
		}
		
		#endregion
		
		#region Managed
		
		/// <param name="propertyNameMap">Not used: the schema holds the text of its keys.</param>
		public static string SchemaToString(in NativeJsonSchema schema,
			IReadOnlyDictionary<int, string> nodeNameMap,
			IReadOnlyDictionary<int, string> propertyNameMap)
		{
			if (schema.IsCreated == false)
				return "<color=red><Empty Schema></color>";
			
			var writer = new JsonWriter(new StringBuilder());

			var nodes = schema.Nodes;
			var properties = schema.Properties;
			var keys = schema.Keys;
			
			var referenceCounts = new NativeArray<int>(nodes.Length, Allocator.Temp);
			var visited = new NativeBitArray(nodes.Length, Allocator.Temp);

			CountReferences(in nodes, in properties, ref referenceCounts);

			var context = new FromSchemaContext();
			Step(ref writer, nodes.Length - 1, in nodes, in properties, in keys, ref visited, ref referenceCounts, nodeNameMap, ref context);
			referenceCounts.Dispose();
			visited.Dispose();
			
			writer.Trim();
			
			return writer.ToString();
		}
		
		private static void Step(ref JsonWriter writer, int nodeIndex,
			in NativeArray<RuntimeJsonSchemaNode>.ReadOnly nodes,
			in NativeArray<RuntimeJsonSchemaProperty>.ReadOnly properties,
			in NativeArray<byte>.ReadOnly keys,
			ref NativeBitArray visited,
			ref NativeArray<int> referenceCounts,
			IReadOnlyDictionary<int, string> nodeNameMap,
			ref FromSchemaContext context)
		{
			var node = nodes[nodeIndex];

			if (referenceCounts[nodeIndex] > 1 && node.Type is JsonSchemaType.Object or JsonSchemaType.Array)
			{
				if (visited.IsSet(nodeIndex))
				{
					writer.Append("<color=yellow>#ref(");

					AppendReferenceName(ref writer, nodeIndex, nodeNameMap);

					writer.Append(")</color>");
				
					if (context.IsCommaRequired)
						writer.Append(',');
				
					writer.AppendLine();
					return;
				}
				
				visited.Set(nodeIndex, true);
				
				writer.Append("<color=yellow>#anchor(");

				AppendReferenceName(ref writer, nodeIndex, nodeNameMap);

				writer.Append(")</color> ");
			}
			
			if (node.IsNullable)
			{
				writer.Append(InfoColor);
				writer.AppendRaw("#nullable</color> ");
			}

			switch (node.Type)
			{
				case JsonSchemaType.Object:
					if (node.AllowAdditionalProperties)
					{
						writer.Append(InfoColor);
						writer.AppendRaw("#flexible</color> ");
					}

					writer.Append(ColorStrings[context.Depth % ColorStrings.Length]);
					writer.AppendRaw('{');
					writer.AppendRaw(ColorEndingString);
					writer.IncrementIndent();
					writer.AppendLine();
					
					var nestedContext = new FromSchemaContext { Depth = context.Depth + 1 };

					var start = node.PropertiesStartIndex;
					var end = math.min(start + node.RequiredPropertiesCount, properties.Length);
					nestedContext.LastIndex = end + node.OptionalPropertiesCount - 1;
					for (var propertyIndex = start; propertyIndex < end; propertyIndex++)
					{
						var property = properties[propertyIndex];
						writer.Append('\"');
						
						AppendKey(ref writer, property, in keys);
						
						writer.Append("\": ");

						nestedContext.Index = propertyIndex;

						Step(ref writer, property.NodeIndex, in nodes, in properties, in keys, ref visited, ref referenceCounts, nodeNameMap, ref nestedContext);
					}

					start = end;
					end = math.min(start + node.OptionalPropertiesCount, properties.Length);
					nestedContext.LastIndex = end - 1;
					for (var propertyIndex = start; propertyIndex < end; propertyIndex++)
					{
						var property = properties[propertyIndex];
						writer.Append(InfoColor);
						writer.AppendRaw("#optional</color> \"");
						
						AppendKey(ref writer, property, in keys);
						
						writer.AppendRaw("\": ");

						nestedContext.Index = propertyIndex;

						Step(ref writer, property.NodeIndex, in nodes, in properties, in keys, ref visited, ref referenceCounts, nodeNameMap, ref nestedContext);
					}

					writer.DecrementIndent();
					writer.Append(ColorStrings[context.Depth % ColorStrings.Length]);
					writer.AppendRaw('}');
					writer.AppendRaw(ColorEndingString);
					break;
				case JsonSchemaType.Array:
					if (node.EnforceUniqueElements)
						AppendUnique(ref writer, node, in nodes, in properties, in keys);
					
					writer.Append(ColorStrings[context.Depth % ColorStrings.Length]);
					writer.AppendRaw('[');
					writer.AppendRaw(ColorEndingString);
					writer.IncrementIndent();
					writer.AppendLine();

					var elementContext = new FromSchemaContext { Depth = context.Depth + 1 };
					Step(ref writer, node.ArrayElementSchemaIndex, in nodes, in properties, in keys, ref visited, ref referenceCounts, nodeNameMap, ref elementContext);

					writer.DecrementIndent();
					writer.Append(ColorStrings[context.Depth % ColorStrings.Length]);
					writer.AppendRaw(']');
					writer.AppendRaw(ColorEndingString);
					break;
				case JsonSchemaType.String:
					AppendString(ref writer, node);
					break;
				case JsonSchemaType.Number:
					AppendNumber(ref writer, node);
					break;
				case JsonSchemaType.Boolean:
					writer.Append("<color=yellow>#bool</color>");
					break;
				default:
					writer.Append("<color=yellow>#any</color>");
					break;
			}

			if (context.IsCommaRequired)
				writer.Append(',');

			writer.AppendLine();
		}

		// How often each node is used by those that the root leads to. A nullable object shares its properties with the one it
		// was copied from, so they are counted for each object, not once
		private static void CountReferences(in NativeArray<RuntimeJsonSchemaNode>.ReadOnly nodes,
			in NativeArray<RuntimeJsonSchemaProperty>.ReadOnly properties, ref NativeArray<int> referenceCounts)
		{
			var remaining = new NativeList<int>(nodes.Length, Allocator.Temp);

			Count(nodes.Length - 1, ref referenceCounts, ref remaining);

			for (var next = 0; next < remaining.Length; next++)
			{
				var node = nodes[remaining[next]];

				if (node.Type == JsonSchemaType.Array)
					Count(node.ArrayElementSchemaIndex, ref referenceCounts, ref remaining);

				if (node.Type != JsonSchemaType.Object)
					continue;

				for (var i = node.RequiredPropertiesCount + node.OptionalPropertiesCount - 1; i >= 0; i--)
					Count(properties[node.PropertiesStartIndex + i].NodeIndex, ref referenceCounts, ref remaining);
			}

			remaining.Dispose();
		}

		private static void Count(int nodeIndex, ref NativeArray<int> referenceCounts, ref NativeList<int> remaining)
		{
			if (referenceCounts[nodeIndex]++ == 0)
				remaining.Add(nodeIndex);
		}

		// As in a schema's text: with the escapes JSON requires
		private static void AppendUnique(ref JsonWriter writer, in RuntimeJsonSchemaNode array,
			in NativeArray<RuntimeJsonSchemaNode>.ReadOnly nodes, in NativeArray<RuntimeJsonSchemaProperty>.ReadOnly properties,
			in NativeArray<byte>.ReadOnly keys)
		{
			writer.Append(InfoColor);
			writer.AppendRaw("#unique");

			if (array.UniquePropertyIndex >= 0)
			{
				writer.AppendRaw("(\"");
				AppendKey(ref writer,
					properties[nodes[array.ArrayElementSchemaIndex].PropertiesStartIndex + array.UniquePropertyIndex], in keys);
				writer.AppendRaw("\")");
			}

			writer.AppendRaw("</color> ");
		}

		private static void AppendKey(ref JsonWriter writer, in RuntimeJsonSchemaProperty property,
			in NativeArray<byte>.ReadOnly keys)
		{
			foreach (var c in Encoding.UTF8.GetString(keys.AsReadOnlySpan().Slice(property.KeyOffset, property.KeyLength)))
			{
				if (c < 0x20)
				{
					writer.AppendRaw("\\u");
					writer.AppendRaw(((int)c).ToString("x4"));
					continue;
				}

				if (c == '"' || c == '\\')
					writer.AppendRaw('\\');

				writer.AppendRaw(c);
			}
		}

		private static void AppendString(ref JsonWriter writer, in RuntimeJsonSchemaNode node)
		{
			writer.Append("<color=yellow>#string</color>");
			writer.AppendRaw(InfoColor);
			writer.AppendRaw("(empty: ");
			writer.AppendRaw(node.CanBeEmpty);

			if (node.HasMinLength)
			{
				writer.AppendRaw(", min: ");
				writer.AppendRaw((long)node.MinLength);
			}

			if (node.HasMaxLength)
			{
				writer.AppendRaw(", max: ");
				writer.AppendRaw((long)node.MaxLength);
			}

			writer.AppendRaw(")</color>");
		}

		private static void AppendNumber(ref JsonWriter writer, in RuntimeJsonSchemaNode node)
		{	
			if (node.IsWholeNumber)
			{
				writer.Append("<color=yellow>#number</color>");

				if (node.IsUnsigned)
				{
					writer.Append(InfoColor);
					writer.AppendRaw("(min: ");
					writer.AppendRaw(node.MinULong);
					writer.AppendRaw(", max: ");
					writer.AppendRaw(node.MaxULong);
					writer.AppendRaw(")</color>");
					return;
				}

				if ((node.NumberOptions & JsonNumberOptions.InRange) == JsonNumberOptions.InRange)
				{
					writer.Append(InfoColor);
					writer.AppendRaw("(min: ");
					writer.AppendRaw(node.MinLong);
					writer.AppendRaw(',');
					writer.AppendRaw(" max: ");
					writer.AppendRaw(node.MaxLong);
					writer.AppendRaw(")</color>");
					return;
				}
					
				if ((node.NumberOptions & JsonNumberOptions.MinBound) != 0)
				{
					writer.Append(InfoColor);
					writer.AppendRaw("(min: ");
					writer.AppendRaw(node.MinLong);
					writer.AppendRaw(")</color>");
					return;
				}
					
				if ((node.NumberOptions & JsonNumberOptions.MaxBound) != 0)
				{
					writer.Append(InfoColor);
					writer.AppendRaw("(max: ");
					writer.AppendRaw(node.MaxLong);
					writer.AppendRaw(")</color>");
				}
					
				return;
			}
				
			writer.Append("<color=yellow>#decimal</color>");
							
			if ((node.NumberOptions & JsonNumberOptions.InRange) == JsonNumberOptions.InRange)
			{
				writer.Append(InfoColor);
				writer.AppendRaw("(min: ");
				writer.AppendRaw(node.MinDouble);
				writer.AppendRaw(',');
				writer.AppendRaw(" max: ");
				writer.AppendRaw(node.MaxDouble);
				writer.AppendRaw(")</color>");
				return;
			}

			if ((node.NumberOptions & JsonNumberOptions.MinBound) != 0)
			{
				writer.Append(InfoColor);
				writer.AppendRaw("(min: ");
				writer.AppendRaw(node.MinDouble);
				writer.AppendRaw(")</color>");
				return;
			}

			if ((node.NumberOptions & JsonNumberOptions.MaxBound) != 0)
			{
				writer.Append(InfoColor);
				writer.AppendRaw("(max: ");
				writer.AppendRaw(node.MaxDouble);
				writer.AppendRaw(")</color>");
			}
		}

		private static void AppendReferenceName(ref JsonWriter writer, int nodeIndex,
			IReadOnlyDictionary<int, string> nodeNameMap = null)
		{
			if (nodeNameMap == null || nodeNameMap.TryGetValue(nodeIndex, out var anchorName) == false)
			{
				writer.AppendRaw("Anchor_");
				writer.AppendRaw(nodeIndex);
				return;
			}

			writer.AppendRaw(anchorName);
		}
		
		#endregion

		private struct FromSchemaContext
		{
			public int Index;
			public int LastIndex;
			public int Depth;
			
			public bool IsCommaRequired => Index < LastIndex;
		}
		
		#endregion
	}
}