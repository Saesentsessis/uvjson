using System;
using System.Collections.Generic;
using System.Text;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Runtime;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Utils
{
	[BurstCompile]
	public static class JsonUtils
	{
		private const string InfoColor = "<color=#ccffee>";
		private const string ColorEndingString = "</color>";

		private static readonly string[] ColorStrings =
		{
			"<color=#ff00c1>",
			"<color=#0affc2>",
			"<color=#ffa10a>",
			"<color=#ff600a>",
			"<color=#f50062>"
		};

		#region Extract Data
		
		public static unsafe void ExtractTags(NativeArray<byte> utf8String, ref UnsafeList<RangeInt> refRanges,
			ref UnsafeList<RangeInt> anchorRanges)
		{
			var dataPtr = utf8String.GetUnsafeReadOnlyPtr();
			
			ExtractTagsInternal((byte*)dataPtr, utf8String.Length, ref refRanges, ref anchorRanges);
		}
		
		public static unsafe void ExtractTags(ReadOnlySpan<byte> utf8String, ref UnsafeList<RangeInt> refRanges, ref UnsafeList<RangeInt> anchorRanges)
		{
			fixed (byte* dataPtr = utf8String)
				ExtractTagsInternal(dataPtr, utf8String.Length, ref refRanges, ref anchorRanges);
		}

		[BurstCompile(DisableSafetyChecks = true)]
		public static unsafe void ExtractTagsInternal(byte* dataPtr, int length, 
		    ref UnsafeList<RangeInt> refRanges, ref UnsafeList<RangeInt> anchorRanges)
		{
			// Little-endian hex representations of the target strings
			const uint RefMagic = 0x28666572;               // "ref("
			const ulong AnchorMagic = 0x28726F68636E61;     // "anchor("
			const ulong AnchorMask = 0x00FFFFFFFFFFFFFF;    // Masks out the 8th byte
			
		    byte* current = dataPtr;
		    byte* end = dataPtr + length;
		    
		    // Limit search by 8 bytes to safely allow 64-bit SWAR reads without out-of-bounds access
		    byte* searchLimit = end - 8;

		    while (current < searchLimit)
		    {
		        while (current < searchLimit && *current != '#')
		        {
		            current++;
		        }
		       
		        if (current >= searchLimit)
		            break;

		        bool isRef = false;
		        bool isAnchor = false;
		        byte* startParams = null;

		        // SWAR Match: Read 4 or 8 bytes into a register and compare once
		        uint checkRef = *(uint*)(current + 1);
		        ulong checkAnchor = *(ulong*)(current + 1) & AnchorMask;

		        if (checkRef == RefMagic)
		        {
		            isRef = true;
		            startParams = current + 5;
		        }
		        else if (checkAnchor == AnchorMagic)
		        {
		            isAnchor = true;
		            startParams = current + 8;
		        }

		        if (!isRef && !isAnchor)
		        {
		            current++;
		            continue;
		        }

		        byte* innerCurrent = startParams;
		        while (innerCurrent < end && *innerCurrent != ')')
		        {
		            innerCurrent++;
		        }
		       
		        if (innerCurrent < end)
		        {
		            int startOffset = (int)(startParams - dataPtr);
		            int paramLength = (int)(innerCurrent - startParams);
		            var range = new RangeInt(startOffset, paramLength);

		            if (isRef)
		                refRanges.AddNoResize(range); 
		            else
		                anchorRanges.AddNoResize(range);
		              
		            current = innerCurrent + 1;
		            continue;
		        }
		       
		        current++;
		    }
		}

		public static unsafe void ExtractProperties(NativeArray<byte> utf8String, ref UnsafeList<RangeInt> ranges)
		{
			var dataPtr = utf8String.GetUnsafeReadOnlyPtr();
			
			ExtractPropertiesInternal((byte*)dataPtr, utf8String.Length, ref ranges);
		}

		public static unsafe void ExtractProperties(ReadOnlySpan<byte> utf8String, ref UnsafeList<RangeInt> ranges)
		{
			fixed (byte* dataPtr = utf8String)
				ExtractPropertiesInternal(dataPtr, utf8String.Length, ref ranges);
		}

		[BurstCompile(DisableSafetyChecks = true)]
		public static unsafe void ExtractPropertiesInternal(byte* dataPtr, int length, ref UnsafeList<RangeInt> ranges)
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
			
			var referenceCounts = new NativeArray<int>(nodes.Length, Allocator.Temp);
			var visited = new NativeBitArray(nodes.Length, Allocator.Temp);

			try
			{
				referenceCounts[^1] = 1;

				foreach (var property in properties)
					referenceCounts[property.NodeIndex]++;

				foreach (var node in nodes)
					if (node.Type == JsonSchemaType.Array)
						referenceCounts[node.ArrayElementSchemaIndex]++;

				var context = new FromSchemaContext();
				Step(ref writer, nodes.Length - 1, in nodes, in properties, ref visited, ref referenceCounts,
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
						
						if (symbols.HashToRangeMap.TryGetValue(property.GetHashCode(), out var propertyNameRange))
						{
							var bytes = symbols.Get(propertyNameRange);

							using var nameArray = new NativeArray<char>(bytes.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
							var length = Encoding.UTF8.GetDecoder().GetChars(bytes, nameArray.AsSpan(), false);
							
							for (int i = 0; i < length; i++)
								writer.AppendRaw(nameArray[i]);
						}
						else
							writer.AppendRaw(property.GetHashCode());
						
						writer.Append("\": ");

						nestedContext.Index = propertyIndex;

						Step(ref writer, property.NodeIndex, in nodes, in properties, ref visited, ref referenceCounts, in symbols, ref nestedContext);
					}

					start = end;
					end = math.min(start + node.OptionalPropertiesCount, properties.Length);
					nestedContext.LastIndex = end - 1;
					for (var propertyIndex = start; propertyIndex < end; propertyIndex++)
					{
						var property = properties[propertyIndex];
						writer.Append(InfoColor);
						writer.AppendRaw("#optional</color> \"");

						if (symbols.HashToRangeMap.TryGetValue(property.GetHashCode(), out var propertyNameRange))
						{
							var bytes = symbols.Get(propertyNameRange);

							using var nameArray = new NativeArray<char>(bytes.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
							var length = Encoding.UTF8.GetDecoder().GetChars(bytes, nameArray.AsSpan(), false);
							
							for (int i = 0; i < length; i++)
								writer.AppendRaw(nameArray[i]);
						}
						else
							writer.AppendRaw(property.GetHashCode());
						
						writer.Append("\": ");

						context.Index = propertyIndex;

						Step(ref writer, property.NodeIndex, in nodes, in properties, ref visited, ref referenceCounts, in symbols, ref nestedContext);
					}

					writer.DecrementIndent();
					writer.Append(ColorStrings[context.Depth % ColorStrings.Length]);
					writer.AppendRaw('}');
					writer.AppendRaw(ColorEndingString);
					break;
				case JsonSchemaType.Array:
					if (node.EnforceUniqueElements)
					{
						writer.Append(InfoColor);
						writer.AppendRaw("#unique</color> ");
					}
					
					writer.Append(ColorStrings[context.Depth % ColorStrings.Length]);
					writer.AppendRaw('[');
					writer.AppendRaw(ColorEndingString);
					writer.IncrementIndent();
					writer.AppendLine();

					context.Depth++;
					
					Step(ref writer, node.ArrayElementSchemaIndex, in nodes, in properties, ref visited, ref referenceCounts, in symbols, ref context);

					context.Depth--;
					
					writer.DecrementIndent();
					writer.Append(ColorStrings[context.Depth % ColorStrings.Length]);
					writer.AppendRaw(']');
					writer.AppendRaw(ColorEndingString);
					break;
				case JsonSchemaType.String:
					writer.Append("<color=yellow>#string</color>");
					writer.AppendRaw(InfoColor);
					writer.AppendRaw("(empty: ");
					writer.AppendRaw(node.CanBeEmpty);
					writer.AppendRaw(")</color>");
					break;
				case JsonSchemaType.Number:
					AppendNumber(ref writer, node);
					break;
				case JsonSchemaType.Boolean:
					writer.Append("<color=yellow>#bool</color>");
					break;
				default:
					writer.Append("<color=yellow>#null</color>");
					break;
			}

			if (context.IsCommaRequired)
				writer.AppendRaw(',');

			writer.AppendLine();
		}
		
		private static void AppendReferenceName(ref JsonWriter writer, int nodeIndex,
			in NativeJsonSchemaSymbols symbols)
		{
			if (symbols.HashToRangeMap.TryGetValue(nodeIndex, out var anchorNameRange) == false)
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
		
		public static string SchemaToString(in NativeJsonSchema schema,
			IReadOnlyDictionary<int, string> nodeNameMap,
			IReadOnlyDictionary<int, string> propertyNameMap)
		{
			if (schema.IsCreated == false)
				return "<color=red><Empty Schema></color>";
			
			var writer = new JsonWriter(new StringBuilder());

			var nodes = schema.Nodes;
			var properties = schema.Properties;
			
			var referenceCounts = new NativeArray<int>(nodes.Length, Allocator.Temp);
			var visited = new NativeBitArray(nodes.Length, Allocator.Temp);

			referenceCounts[^1] = 1;

			foreach (var property in properties)
				referenceCounts[property.NodeIndex]++;

			foreach (var node in nodes)
				if (node.Type == JsonSchemaType.Array)
					referenceCounts[node.ArrayElementSchemaIndex]++;

			var context = new FromSchemaContext();
			Step(ref writer, nodes.Length - 1, in nodes, in properties, ref visited, ref referenceCounts, nodeNameMap, propertyNameMap, ref context);
			referenceCounts.Dispose();
			visited.Dispose();
			
			writer.Trim();
			
			return writer.ToString();
		}
		
		private static void Step(ref JsonWriter writer, int nodeIndex,
			in NativeArray<RuntimeJsonSchemaNode>.ReadOnly nodes,
			in NativeArray<RuntimeJsonSchemaProperty>.ReadOnly properties,
			ref NativeBitArray visited,
			ref NativeArray<int> referenceCounts,
			IReadOnlyDictionary<int, string> nodeNameMap,
			IReadOnlyDictionary<int, string> propertyNameMap,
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
					
					var nestedContext = new FromSchemaContext();

					var start = node.PropertiesStartIndex;
					var end = math.min(start + node.RequiredPropertiesCount, properties.Length);
					nestedContext.LastIndex = end + node.OptionalPropertiesCount - 1;
					for (var propertyIndex = start; propertyIndex < end; propertyIndex++)
					{
						var property = properties[propertyIndex];
						writer.Append('\"');
						
						if (propertyNameMap != null && propertyNameMap.TryGetValue(property.GetHashCode(), out var propertyName))
							writer.Append(propertyName);
						else
							writer.Append(property.GetHashCode());
						
						writer.Append("\": ");

						nestedContext.Index = propertyIndex;

						Step(ref writer, property.NodeIndex, in nodes, in properties, ref visited, ref referenceCounts, nodeNameMap, propertyNameMap, ref nestedContext);
					}

					start = end;
					end = math.min(start + node.OptionalPropertiesCount, properties.Length);
					nestedContext.LastIndex = end - 1;
					for (var propertyIndex = start; propertyIndex < end; propertyIndex++)
					{
						var property = properties[propertyIndex];
						writer.Append(InfoColor);
						writer.AppendRaw("#optional</color> \"");
						
						if (propertyNameMap != null && propertyNameMap.TryGetValue(property.GetHashCode(), out var propertyName))
							writer.AppendRaw(propertyName);
						else
							writer.AppendRaw(property.GetHashCode());
						
						writer.AppendRaw("\": ");

						nestedContext.Index = propertyIndex;

						Step(ref writer, property.NodeIndex, in nodes, in properties, ref visited, ref referenceCounts, nodeNameMap, propertyNameMap, ref nestedContext);
					}

					writer.DecrementIndent();
					writer.Append(ColorStrings[context.Depth % ColorStrings.Length]);
					writer.AppendRaw('}');
					writer.AppendRaw(ColorEndingString);
					break;
				case JsonSchemaType.Array:
					if (node.EnforceUniqueElements)
					{
						writer.Append(InfoColor);
						writer.AppendRaw("#unique</color> ");
					}
					
					writer.Append(ColorStrings[context.Depth % ColorStrings.Length]);
					writer.AppendRaw('[');
					writer.AppendRaw(ColorEndingString);
					writer.IncrementIndent();
					writer.AppendLine();

					Step(ref writer, node.ArrayElementSchemaIndex, in nodes, in properties, ref visited, ref referenceCounts, nodeNameMap, propertyNameMap, ref context);

					writer.DecrementIndent();
					writer.Append(ColorStrings[context.Depth % ColorStrings.Length]);
					writer.AppendRaw(']');
					writer.AppendRaw(ColorEndingString);
					break;
				case JsonSchemaType.String:
					writer.Append("<color=yellow>#string</color>");
					writer.AppendRaw(InfoColor);
					writer.AppendRaw("(empty: ");
					writer.AppendRaw(node.CanBeEmpty);
					writer.AppendRaw(")</color>");
					break;
				case JsonSchemaType.Number:
					AppendNumber(ref writer, node);
					break;
				case JsonSchemaType.Boolean:
					writer.Append("<color=yellow>#bool</color>");
					break;
				default:
					writer.Append("<color=yellow>#null</color>");
					break;
			}

			if (context.IsCommaRequired)
				writer.Append(',');

			writer.AppendLine();
		}

		private static void AppendNumber(ref JsonWriter writer, in RuntimeJsonSchemaNode node)
		{	
			if (node.IsWholeNumber)
			{
				writer.Append("<color=yellow>#number</color>");
				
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