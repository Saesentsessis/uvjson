using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Saesentsessis.Json.Schema;
using Saesentsessis.Json.Schema.Runtime;
using Saesentsessis.Json.Schema.Utils;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Validation.Implementations
{ 
//  ToDo: validation fixes required.
// 	[Serializable]
// 	public sealed class IsValidJsonSchemaLegacy : ITextValidationRule
// 	{
// 		private const int ScopeDepthLimit = 64;
// 		
// 		[SerializeField] private JsonSchemaDescriptor schema;
// 		[SerializeField] private bool allowEmpty;
// 		
// 		public bool Process(ReadOnlySpan<char> data, out FixedString512Bytes error)
// 		{
// 			Context context;
// 			{
// 				ref readonly var runtimeSchema = ref schema.RuntimeSchema;
//
// 				NativeArray<RuntimeJsonSchemaProperty> properties = default;
//
// 				if (runtimeSchema.Properties.Length > 0)
// 				{
// 					properties = new NativeArray<RuntimeJsonSchemaProperty>(runtimeSchema.Properties.Length,
// 						Allocator.Temp, NativeArrayOptions.UninitializedMemory);
// 					
// 					NativeArray<RuntimeJsonSchemaProperty>.Copy(runtimeSchema.Properties, properties);
// 				}
// 				
// 				context = new Context
// 				{
// 					Nodes = runtimeSchema.Nodes,
// 					Properties = properties
// 				};
// 			}
//
// 			try
// 			{
// 				SkipWhitespaces(data, ref context);
//
// 				// Bail out early if empty string is a valid JSON
// 				if (allowEmpty && context.Index >= data.Length)
// 				{
// 					error = default;
// 					return true;
// 				}
//
// 				// Or throw an error if it should not be empty
// 				if (context.Index >= data.Length)
// 				{
// 					error = "Stream is empty. If this is the desired input - leave 'allowEmpty' checked. (";
// 					AppendPosition(data, context.Index, ref error);
// 					error.Append(')');
// 					return false;
// 				}
//
// 				if (ParseValue(data, context.Nodes[^1], ref context, out error) == false)
// 					return false;
//
// 				SkipWhitespaces(data, ref context);
// 				
// 				// Return true only if JSON length plus any paddings strictly equal to the span's length
// 				return context.Index == data.Length;
// 			}
// 			finally
// 			{
// 				context.Dispose();
// 			}
// 		}
//
// 		public override string ToString()
// 		{
// 			return "[LegacyJsonSchemaValidator]";
// 		}
// 		
// 		private static bool ParseValue(ReadOnlySpan<char> data, in RuntimeJsonSchemaNode schema, ref Context context,
// 			out FixedString512Bytes error)
// 		{
// 			context.Depth++;
// 			
// 			// Bail out early if we reached high JSON scope depth
// 			if (context.Depth >= ScopeDepthLimit)
// 			{
// 				error = "Reached scope recursion limit. (";
// 				AppendPosition(data, context.Index, ref error);
// 				error.Append(')');
// 				return false;
// 			}
//
// 			SkipWhitespaces(data, ref context);
//
// 			// Invalidate if we hit end of span
// 			if (context.Index >= data.Length)
// 			{
// 				error = "Reached end of the stream while parsing value. (";
// 				AppendPosition(data, context.Index, ref error);
// 				error.Append(')');
// 				return false;
// 			}
//
// 			var c = data[context.Index];
// 			
// 			var result = c switch
// 			{
// 				'{' => ParseObject(data, in schema, ref context, out error), // objects { }
// 				'[' => ParseArray(data, in schema, ref context, out error), // arrays [ ]
// 				'"' => ParseString(data, in schema, ref context, out error), // strings "str"
// 				't' or 'f' => ParseBoolean(data, in schema, ref context, out error), // true, false
// 				'n' => ParseNull(data, in schema, ref context, out error), // null
// 				'-' or (>= '0' and <= '9') => ParseNumber(data, in schema, ref context, out error), // numbers
// 				_ => ReturnInvalid(data, ref context, out error)
// 			};
//
// 			context.Depth--;
// 			
// 			return result;
// 		}
//
// 		private static bool ParseObject(ReadOnlySpan<char> data, in RuntimeJsonSchemaNode schema, ref Context context,
// 			out FixedString512Bytes error)
// 		{
// 			if (schema.Type != JsonSchemaType.Object)
// 			{
// 				error = "Found invalid argument: Expected 'Object', got '";
// 				error.Append(schema.Type.ToString());
// 				error.Append((FixedString32Bytes)"'. (");
// 				AppendPosition(data, context.Index, ref error);
// 				error.Append(')');
// 				return false;
// 			}
// 			
// 			context.Index++; // Skip '{'
// 			SkipWhitespaces(data, ref context);
// 			
// 			// Invalidate if we hit end of span
// 			if (context.Index >= data.Length)
// 			{
// 				error = "Reached end of the stream while parsing object. (";
// 				AppendPosition(data, context.Index, ref error);
// 				error.Append(')');
// 				return false;
// 			}
//
// 			var requiredLeft = schema.RequiredPropertiesCount;
// 			var optionalLeft = schema.OptionalPropertiesCount;
// 			
// 			// Empty object
// 			if (data[context.Index] == '}')
// 			{
// 				if (requiredLeft > 0)
// 				{
// 					error = "Error while parsing object: Missing required fields. (";
// 					AppendPosition(data, context.Index, ref error);
// 					error.Append(')');
// 					return false;
// 				}
// 				
// 				error = default;
// 				context.Index++;
// 				return true;
// 			}
//
// 			while (true)
// 			{
// 				// Validate key:
// 				SkipWhitespaces(data, ref context);
//
// 				if (context.Index >= data.Length)
// 				{
// 					error = "Reached end of stream while parsing key. (";
// 					AppendPosition(data, context.Index, ref error);
// 					error.Append(')');
// 					return false;
// 				}
// 				
// 				if (data[context.Index] is not '\"')
// 				{
// 					error = "Error while parsing object: Expected '\"', got '";
// 					error.Append(data[context.Index]);
// 					error.Append((FixedString32Bytes)"' (");
// 					AppendPosition(data, context.Index, ref error);
// 					error.Append(')');
// 					return false;
// 				}
//
// 				if (ExtractKey(data, ref context, out error, out var range) == false)
// 					return false;
//
// 				var hash = StringUtils.CalculateFNV1aHash(data.Slice(range.start, range.length));
// 				var childNodeIndex = -1;
// 				
// 				for (var i = requiredLeft + schema.PropertiesStartIndex - 1; i >= schema.PropertiesStartIndex; i--)
// 				{
// 					var property = context.Properties[i];
//
// 					if (property.Equals(hash) == false)
// 						continue;
//
// 					var lastIndex = requiredLeft + schema.PropertiesStartIndex;
// 					childNodeIndex = property.NodeIndex;
// 					requiredLeft--;
// 					
// 					// Swap and pop
// 					(context.Properties[childNodeIndex], context.Properties[lastIndex])
// 						= (context.Properties[lastIndex], context.Properties[childNodeIndex]);
// 					
// 					break;
// 				}
//
// 				if (childNodeIndex == -1)
// 				{
// 					var start = schema.PropertiesStartIndex + schema.RequiredPropertiesCount;
// 					for (var i = optionalLeft + start - 1; i >= start; i--)
// 					{
// 						var property = context.Properties[i];
// 						
// 						if (property.Equals(hash) == false)
// 							continue;
//
// 						var lastIndex = optionalLeft + start;
// 						childNodeIndex = property.NodeIndex;
// 						optionalLeft--;
// 						
// 						// Swap and pop
// 						(context.Properties[childNodeIndex], context.Properties[lastIndex])
// 							= (context.Properties[lastIndex], context.Properties[childNodeIndex]);
// 						
// 						break;
// 					}
// 				}
//
// 				if (childNodeIndex == -1 && schema.AllowAdditionalProperties == false)
// 				{
// 					error = "Error while parsing object: Additional properties is not allowed. (";
// 					AppendPosition(data, context.Index, ref error);
// 					error.Append(')');
// 					return false;
// 				}
// 				
// 				// Validate colon:
// 				SkipWhitespaces(data, ref context);
//
// 				if (context.Index >= data.Length || data[context.Index] != ':')
// 				{
// 					error = "Error while parsing object: Expected ':', got '";
// 					error.Append(data[context.Index]);
// 					error.Append((FixedString32Bytes)"'. (");
// 					AppendPosition(data, context.Index, ref error);
// 					error.Append(')');
// 					return false;
// 				}
//
// 				context.Index++;
// 				
// 				// Validate value:
// 				if (childNodeIndex == -1)
// 				{
// 					ref var castedContext = ref Unsafe.As<Context, IsValidJsonLegacy.Context>(ref context);
// 					
// 					if (IsValidJsonLegacy.ParseValue(data, ref castedContext, out error) == false)
// 						return false;
// 				}
// 				else if (ParseValue(data, context.Nodes[childNodeIndex], ref context, out error) == false)
// 					return false;
//
// 				// Validate comma or end of object:
// 				SkipWhitespaces(data, ref context);
//
// 				if (context.Index >= data.Length)
// 				{
// 					error = "Reached end of stream while parsing value. (";
// 					AppendPosition(data, context.Index, ref error);
// 					error.Append(')');
// 					return false;
// 				}
//
// 				switch (data[context.Index])
// 				{
// 					// End of object - valid if all required fields were found
// 					case '}':
// 						if (requiredLeft > 0)
// 						{
// 							error = "Error while parsing object: Missing one or more required fields. (";
// 							AppendPosition(data, context.Index, ref error);
// 							error.Append(')');
// 							return false;
// 						}
// 						
// 						context.Index++;
// 						return true;
// 					// Comma - look further to the next child of an object
// 					case ',':
// 						if (schema.AllowAdditionalProperties == false && optionalLeft + requiredLeft == 0)
// 						{
// 							error = "Error while parsing object: Additional properties is not allowed. (";
// 							AppendPosition(data, context.Index, ref error);
// 							error.Append(')');
// 							return false;
// 						}
// 						
// 						context.Index++;
// 						break;
// 					// Anything else - invalid
// 					default:
// 						error = "Error while parsing object: Found invalid symbol '";
// 						error.Append(data[context.Index]);
// 						error.Append((FixedString32Bytes)"'. (");
// 						AppendPosition(data, context.Index, ref error);
// 						error.Append(')');
// 						return false;
// 				}
// 			}
// 		}
// 		
// 		private static bool ParseArray(ReadOnlySpan<char> data, in RuntimeJsonSchemaNode schema, ref Context context,
// 			out FixedString512Bytes error)
// 		{
// 			// Invalidate if we found schema miss match
// 			if (schema.Type != JsonSchemaType.Array)
// 			{
// 				error = "Found invalid argument: Expected 'Array', got '";
// 				error.Append(schema.Type.ToString());
// 				error.Append((FixedString32Bytes)"'. (");
// 				AppendPosition(data, context.Index, ref error);
// 				error.Append(')');
// 				return false;
// 			}
// 			
// 			context.Index++; // Skip '['
// 			SkipWhitespaces(data, ref context);
//
// 			// Out of bounds - invalid
// 			if (context.Index >= data.Length)
// 			{
// 				error = "Reached end of stream while parsing array. (";
// 				AppendPosition(data, context.Index, ref error);
// 				error.Append(')');
// 				return false;
// 			}
//
// 			// Empty array
// 			if (data[context.Index] == ']')
// 			{
// 				error = default;
// 				context.Index++;
// 				return true;
// 			}
//
// #if UNITY_6000_0_OR_NEWER
// 			ref readonly var elementSchema = ref context.Nodes.UnsafeElementAt(schema.ArrayElementSchemaIndex);
// #else
// 			var elementSchema = context.Nodes[schema.ArrayElementSchemaIndex];
// #endif
//
// 			if (schema.EnforceUniqueElements)
// 			{
// 				var index = 0;
// 				var elementSet = new NativeHashSet<int>(8, Allocator.Temp);
// 				
// 				while (true)
// 				{
// 					var startIndex = context.Index;
// 				
// 					if (ParseValue(data, in elementSchema, ref context, out error) == false)
// 						return false;
//
// 					if (elementSet.Add(StringUtils.CalculateFNV1aHashIgnoreWhitespaces(data.Slice(startIndex, context.Index))) == false)
// 					{
// 						error = "Found duplicate array element at index '";
// 						error.Append(index);
// 						error.Append((FixedString32Bytes)"' (");
// 						AppendPosition(data, context.Index, ref error);
// 						error.Append(')');
// 						return false;
// 					}
//
// 					index++;
// 				
// 					SkipWhitespaces(data, ref context);
// 				
// 					// Out of bounds - invalid
// 					if (context.Index >= data.Length)
// 					{
// 						error = "Reached end of stream while parsing array element. (";
// 						AppendPosition(data, context.Index, ref error);
// 						error.Append(')');
// 						return false;
// 					}
//
// 					switch (data[context.Index])
// 					{
// 						// End of array - valid
// 						case ']':
// 							context.Index++;
// 							return true;
// 						// Comma - look further to the next entry of an array
// 						case ',':
// 							context.Index++;
// 							break;
// 						default:
// 							error = "Error while parsing array: Key is invalid. Must be ',' or ']'. (";
// 							AppendPosition(data, context.Index, ref error);
// 							error.Append(')');
// 							return false;
// 					}
// 				}
// 				// return to previous scope
// 			}
//
// 			while (true)
// 			{
// 				if (ParseValue(data, in elementSchema, ref context, out error) == false)
// 					return false;
// 				
// 				SkipWhitespaces(data, ref context);
// 				
// 				// Out of bounds - invalid
// 				if (context.Index >= data.Length)
// 				{
// 					error = "Reached end of stream while parsing array element. (";
// 					AppendPosition(data, context.Index, ref error);
// 					error.Append(')');
// 					return false;
// 				}
//
// 				switch (data[context.Index])
// 				{
// 					// End of array - valid
// 					case ']':
// 						context.Index++;
// 						return true;
// 					// Comma - look further to the next entry of an array
// 					case ',':
// 						context.Index++;
// 						break;
// 					default:
// 						error = "Error while parsing array: Key is invalid. Must be ',' or ']'. (";
// 						AppendPosition(data, context.Index, ref error);
// 						error.Append(')');
// 						return false;
// 				}
// 			}
// 		}
// 		
// 		private static bool ParseString(ReadOnlySpan<char> data, in RuntimeJsonSchemaNode schema, ref Context context,
// 			out FixedString512Bytes error)
// 		{
// 			if (schema.Type != JsonSchemaType.String)
// 			{
// 				error = "Found invalid argument: Expected 'String', got '";
// 				error.Append(schema.Type.ToString());
// 				error.Append((FixedString32Bytes)"'. (");
// 				AppendPosition(data, context.Index, ref error);
// 				error.Append(')');
// 				return false;
// 			}
// 			
// 			var i = context.Index;
// 			i++; // Skip opening quote ( -> " <- MyString" )
//
// 			while (i < data.Length)
// 			{
// 				var c = data[i];
//
// 				if (c == '"')
// 				{
// 					if (i <= context.Index + 1 && schema.CanBeEmpty == false)
// 					{
// 						error = "Error while parsing string: String is empty. (";
// 						AppendPosition(data, context.Index, ref error);
// 						error.Append(')');
// 						return false;
// 					}
// 					
// 					error = default;
// 					context.Index = ++i;
// 					return true;
// 				}
//
// 				// Handle escape character
// 				if (c == '\\')
// 				{
// 					i++;
//
// 					if (i >= data.Length)
// 					{
// 						error = "Reached end of stream while parsing string. (";
// 						AppendPosition(data, context.Index, ref error);
// 						error.Append(')');
// 						return false;
// 					}
// 					
// 					if (data[i] is not ('"' or '\\' or '/' or 'b' or 'f' or 'n' or 'r' or 't' or 'u'))
// 					{
// 						error = "Invalid string escape character. (";
// 						AppendPosition(data, context.Index, ref error);
// 						error.Append(')');
// 						return false;
// 					}
// 				}
//
// 				i++;
// 			}
//
// 			// Reached the end of the span without finding a closing quote
// 			error = "Reached end of the stream while parsing string. (";
// 			AppendPosition(data, context.Index, ref error);
// 			error.Append(')');
// 			return false;
// 		}
// 		
// 		private static bool ExtractKey(ReadOnlySpan<char> data, ref Context context, out FixedString512Bytes error,
// 			out RangeInt range)
// 		{
// 			var i = context.Index;
// 			i++; // Skip opening quote ( -> " <- MyKey": )
// 		
// 			// Bail out early if there is nothing after opening quote
// 			if (i >= data.Length)
// 			{
// 				error = "Reached end of stream while parsing key. (";
// 				AppendPosition(data, context.Index, ref error);
// 				error.Append(')');
// 				range = default;
// 				return false;
// 			}
// 		
// 			var c = data[i];
// 			
// 			// Invalidate if key starts from anything other than ASCII character or '_'
// 			if (ParsingUtils.IsAsciiLetter(c) == false && c != '_')
// 			{
// 				error = "Error while parsing key: Invalid symbol. (";
// 				AppendPosition(data, context.Index, ref error);
// 				error.Append(')');
// 				range = default;
// 				return false;
// 			}
// 		
// 			i++;
// 			
// 			while (i < data.Length)
// 			{
// 				c = data[i];
// 		
// 				if (ParsingUtils.IsAsciiDigit(c) || ParsingUtils.IsAsciiLetter(c) || c == '_')
// 				{
// 					context.Index = ++i;
// 					continue;
// 				}
// 				
// 				// If we did not find any letters or digits and the last character
// 				// is not closing quote - key is invalid.
// 				if (c != '\"')
// 				{
// 					error = "Error while parsing key: Invalid symbol. (";
// 					AppendPosition(data, context.Index, ref error);
// 					error.Append(')');
// 					range = default;
// 					return false;
// 				}
// 		
// 				error = default;
// 				range = new RangeInt(context.Index + 1, i);
// 				context.Index = ++i; // Skip closing quote ( "MyKey -> " <- )
// 				return true;
// 			}
// 		
// 			// Reached the end of the span without finding a closing quote
// 			error = "Reached end of the stream while parsing key. (";
// 			AppendPosition(data, context.Index, ref error);
// 			error.Append(')');
// 			range = default;
// 			return false;
// 		}
// 		
// 		private static bool ParseBoolean(ReadOnlySpan<char> data, in RuntimeJsonSchemaNode schema, ref Context context,
// 			out FixedString512Bytes error)
// 		{
// 			if (schema.Type != JsonSchemaType.Boolean)
// 			{
// 				error = "Found invalid argument: Expected 'Boolean', got '";
// 				error.Append(schema.Type.ToString());
// 				error.Append((FixedString32Bytes)"'. (");
// 				AppendPosition(data, context.Index, ref error);
// 				error.Append(')');
// 				return false;
// 			}
// 			
// 			var i = context.Index;
//
// 			if (i >= data.Length - 4)
// 			{
// 				error = "Reached end of stream while parsing boolean value. (";
// 				AppendPosition(data, context.Index, ref error);
// 				error.Append(')');
// 				return false;
// 			}
// 			
// 			if (data.Length > i + 4 && data[i] == 'f' && data[i + 1] == 'a' && data[i + 2] == 'l' &&
// 			    data[i + 3] == 's' && data[i + 4] == 'e')
// 			{
// 				error = default;
// 				context.Index += 5;
// 				return true;
// 			}
// 			
// 			if (data[i] == 't' && data[i + 1] == 'r' && data[i + 2] == 'u' && data[i + 3] == 'e')
// 			{
// 				error = default;
// 				context.Index += 4;
// 				return true;
// 			}
//
// 			error = "Invalid literal value: Must be 'true' or 'false'. (";
// 			AppendPosition(data, context.Index, ref error);
// 			error.Append(')');
// 			return true;
// 		}
//
// 		private static bool ParseNull(ReadOnlySpan<char> data, in RuntimeJsonSchemaNode schema, ref Context context,
// 			out FixedString512Bytes error)
// 		{
// 			if (schema.Type != JsonSchemaType.Null)
// 			{
// 				error = "Found invalid argument: Expected 'Null', got '";
// 				error.Append(schema.Type.ToString());
// 				error.Append((FixedString32Bytes)"'. (");
// 				AppendPosition(data, context.Index, ref error);
// 				error.Append(')');
// 				return false;
// 			}
// 			
// 			var i = context.Index;
//
// 			if (data.Length >= i + 4)
// 			{
// 				error = "Reached end of stream while parsing null value. (";
// 				AppendPosition(data, context.Index, ref error);
// 				error.Append(')');
// 				return false;
// 			}
// 			
// 			if (data[i + 1] == 'u' && data[i + 2] == 'l'  && data[i + 3] == 'l')
// 			{
// 				error = default;
// 				context.Index += 4;
// 				return true;
// 			}
// 			
// 			error = "Invalid value: Must be 'null'. (";
// 			AppendPosition(data, context.Index, ref error);
// 			error.Append(')');
// 			return true;
// 		}
// 		
// 		private static bool ParseNumber(ReadOnlySpan<char> data, in RuntimeJsonSchemaNode schema, ref Context context,
// 			out FixedString512Bytes error)
// 		{
// 			if (schema.Type != JsonSchemaType.Number)
// 			{
// 				error = "Found invalid argument: Expected 'Number', got '";
// 				error.Append(schema.Type.ToString());
// 				error.Append((FixedString32Bytes)"'. (");
// 				AppendPosition(data, context.Index, ref error);
// 				error.Append(')');
// 				return false;
// 			}
// 			
// 			var i = context.Index;
//
// 			if (i < data.Length && data[i] == '-')
// 				i++;
//
// 			if (i >= data.Length)
// 			{
// 				error = "Error while parsing number: Reached end of the stream after minus sign. (";
// 				AppendPosition(data, context.Index, ref error);
// 				error.Append(')');
// 				return false;
// 			}
//
// 			// Integer part
// 			var c = data[i];
//
// 			if (c == '0')
// 			{
// 				i++;
// 				
// 				if (i < data.Length && ParsingUtils.IsAsciiDigit(data[i]))
// 				{
// 					error = "Error while parsing number: Leading zeros are not allowed. (";
// 					AppendPosition(data, context.Index, ref error);
// 					error.Append(')');
// 					return false;
// 				}
// 			}
// 			else if (c is >= '1' and <= '9')
// 			{
// 				i++;
// 				while (i < data.Length && ParsingUtils.IsAsciiDigit(data[i]))
// 					i++;
// 			}
// 			else
// 			{
// 				error = "Error while parsing number: Invalid integer part. (";
// 				AppendPosition(data, context.Index, ref error);
// 				error.Append(')');
// 				return false;
// 			}
// 			
// 			// Optional fraction part
// 			if (i < data.Length && data[i] == '.')
// 			{
// 				if (schema.IsWholeNumber)
// 				{
// 					error = "Error while parsing number: Expected integer, got decimal. (";
// 					AppendPosition(data, context.Index, ref error);
// 					error.Append(')');
// 					return false;
// 				}
// 				
// 				i++;
//
// 				if (i >= data.Length || ParsingUtils.IsAsciiDigit(data[i]) == false)
// 				{
// 					error = "Error while parsing number: Missing digits after decimal point. (";
// 					AppendPosition(data, context.Index, ref error);
// 					error.Append(')');
// 					return false;
// 				}
//
// 				while (i < data.Length && ParsingUtils.IsAsciiDigit(data[i]))
// 					i++;
// 			}
// 			
// 			// Optional exponent part
// 			if (i < data.Length && data[i] is 'e' or 'E')
// 			{
// 				if (schema.IsWholeNumber)
// 				{
// 					error = "Error while parsing number: Expected integer, got decimal. (";
// 					AppendPosition(data, context.Index, ref error);
// 					error.Append(')');
// 					return false;
// 				}
// 				
// 				i++;
//
// 				if (i < data.Length && data[i] is '+' or '-')
// 					i++;
//
// 				if (i >= data.Length || ParsingUtils.IsAsciiDigit(data[i]) == false)
// 				{
// 					error = "Error while parsing number: Missing digits in exponent. (";
// 					AppendPosition(data, context.Index, ref error);
// 					error.Append(')');
// 					return false;
// 				}
//
// 				while (i < data.Length && ParsingUtils.IsAsciiDigit(data[i]))
// 					i++;
// 			}
// 			
// 			if (EnsureRange(data.Slice(context.Index, i - context.Index), in schema, ref context, out error) == false)
// 				return false;
// 			
// 			error = default;
// 			context.Index = i;
// 			return true;
// 		}
//
// 		private static bool EnsureRange(ReadOnlySpan<char> data, in RuntimeJsonSchemaNode schema, ref Context context,
// 			out FixedString512Bytes error)
// 		{
// 			// Fast path: If no bounds are set we are skipping parsing entirely
// 			if ((schema.NumberOptions & JsonNumberOptions.InRange) == 0)
// 			{
// 				error = default;
// 				return true;
// 			}
// 			
// 			if (schema.IsWholeNumber)
// 			{
// 				if (long.TryParse(data, out var @long) == false)
// 				{
// 					error = "Error while parsing number: Unable to parse integer. (";
// 					AppendPosition(data, context.Index, ref error);
// 					error.Append(')');
// 					return false;
// 				}
//
// 				if ((schema.NumberOptions & JsonNumberOptions.MinBound) != 0 && @long < schema.MinLong)
// 				{
// 					error = "Error while parsing number: Integer falls below minimum bound. (";
// 					AppendPosition(data, context.Index, ref error);
// 					error.Append(')');
// 					return false;
// 				}
//
// 				if ((schema.NumberOptions & JsonNumberOptions.MaxBound) != 0 && @long > schema.MaxLong)
// 				{
// 					error = "Error while parsing number: Integer exceeds maximum bound. (";
// 					AppendPosition(data, context.Index, ref error);
// 					error.Append(')');
// 					return false;
// 				}
// 				
// 				error = default;
// 				return true;
// 			}
// 			
// 			if (double.TryParse(data, out var @double) == false)
// 			{
// 				error = "Error while parsing number: Unable to parse decimal. (";
// 				AppendPosition(data, context.Index, ref error);
// 				error.Append(')');
// 				return false;
// 			}
//
// 			// 2. Sequential Bitwise Checks
// 			if ((schema.NumberOptions & JsonNumberOptions.MinBound) != 0 && @double < schema.MinDouble)
// 			{
// 				error = "Error while parsing number: Decimal falls below minimum bound. (";
// 				AppendPosition(data, context.Index, ref error);
// 				error.Append(')');
// 				return false;
// 			}
//
// 			if ((schema.NumberOptions & JsonNumberOptions.MaxBound) != 0 && @double > schema.MaxDouble)
// 			{
// 				error = "Error while parsing number: Decimal exceeds maximum bound. (";
// 				AppendPosition(data, context.Index, ref error);
// 				error.Append(')');
// 				return false;
// 			}
//
// 			error = default;
// 			return true;
// 		}
// 		
// 		private static void SkipWhitespaces(ReadOnlySpan<char> data, ref Context context)
// 		{
// 			var i = context.Index;
// 			
// 			while (i < data.Length)
// 			{
// 				var c = data[i];
//
// 				if (c is ' ' or '\t' or '\r' or '\n')
// 				{
// 					i++;
// 					continue;
// 				}
//
// 				break;
// 			}
// 			
// 			context.Index = i;
// 		}
// 		
// 		private static void AppendPosition(ReadOnlySpan<char> data, int index, ref FixedString512Bytes error)
// 		{
// 			var line = 1;
// 			var lineStartIndex = 0;
//     
// 			index = math.min(index, data.Length);
// 			
// 			for (var i = 0; i < index; i++)
// 			{
// 				if (data[i] != '\n')
// 					continue;
// 				
// 				line++;
// 				lineStartIndex = i + 1;
// 			}
//
// 			error.Append(line);
// 			error.Append(':');
// 			error.Append(index - lineStartIndex + 1);
// 		}
//
// 		private static bool ReturnInvalid(ReadOnlySpan<char> data, ref Context context, out FixedString512Bytes error)
// 		{
// 			error = "Error while parsing value: Found invalid character. (";
// 			AppendPosition(data, context.Index, ref error);
// 			error.Append(')');
// 			return false;
// 		}
// 		
// 		[StructLayout(LayoutKind.Sequential)]
// 		public struct Context : IDisposable
// 		{
// 			public int Depth;
// 			public int Index;
// 			
// 			public NativeArray<RuntimeJsonSchemaNode>.ReadOnly Nodes;
// 			public NativeArray<RuntimeJsonSchemaProperty> Properties;
//
// 			public void Dispose()
// 			{
// 				Properties.Dispose();
// 			}
// 		}
// 	}
}