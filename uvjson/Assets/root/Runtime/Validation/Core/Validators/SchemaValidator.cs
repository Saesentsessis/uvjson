using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Saesentsessis.Json.Schema.Validation.Core.Duplicates;
using Unity.Burst.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Validation.Core.Validators
{
	/// <summary>
	/// JSON schema validation, generic over the input encoding. Created on the stack of a <see cref="JsonValidator"/>
	/// call.
	/// </summary>
	/// <remarks>
	/// The single-pass schema validator: <see cref="JsonValidator"/> runs it on inputs shorter than
	/// <see cref="JsonValidator.TwoStageMinimumLength"/>, and it is the reference the two-stage validator
	/// (<see cref="TwoStageSchemaValidator{TUnits,TSource}"/>) is held to.
	/// </remarks>
	internal unsafe struct SchemaValidator<TUnits> where TUnits : struct, ICodeUnits
	{
		private readonly byte* _data;
		private readonly int _length;
		private readonly JsonOperationResult* _result;
		private readonly RuntimeJsonSchemaNode* _nodes;
		private readonly RuntimeJsonSchemaProperty* _properties;
		private readonly byte* _keys;
		private readonly int _rootIndex;
		private readonly JsonValidationOptions _options;
		private readonly int _maxDepth;
		private readonly ulong* _scratch;
		private readonly int _scratchWords;
		private readonly JsonSeenSet* _seenSet;

		private int _depth;
		private int _index;
		private int _scratchUsed;

		/// <param name="scratch">Seen-set words for objects wider than
		/// <see cref="JsonValidationContext.PropertiesWithoutScratch"/> properties (may be null).</param>
		/// <param name="scratchWords">Words at <paramref name="scratch"/>.</param>
		/// <param name="seenSet">For undeclared keys and <c>#unique</c> arrays. Empty, and only left so after a success.</param>
		public SchemaValidator(byte* data, int length, in JsonSchemaView schema, JsonValidationOptions options,
			int maxDepth, ulong* scratch, int scratchWords, JsonSeenSet* seenSet, JsonOperationResult* result)
		{
			_seenSet = seenSet;
			_scratch = scratch;
			_scratchWords = scratchWords;
			_scratchUsed = 0;
			_data = data;
			_length = length;
			_result = result;
			_nodes = schema.Nodes;
			_properties = schema.Properties;
			_keys = schema.Keys;
			_rootIndex = schema.RootToCheck;
			_options = options;
			_maxDepth = maxDepth;
			_depth = 0;
			_index = 0;
		}

		/// <remarks>Writes failures only: <c>*result</c> must hold
		/// <see cref="JsonOperationResult.Succeeded"/> on entry (<see cref="JsonValidator"/> sets it).</remarks>
		public void Run()
		{
			// A byte-order mark at the start is skipped; positions stay relative to the input
			_index = default(TUnits).ByteOrderMarkUnits(_data, _length);
			SkipWhitespaces();

			if ((uint)_index >= (uint)_length)
			{
				// Empty or whitespace-only input
				if ((_options & JsonValidationOptions.AllowEmpty) == 0)
					JsonOperationResult.EmptyStream(_index, out *_result);

				return;
			}

			// Any root value is allowed, and without a root node nothing is known about it
			if ((_rootIndex < 0 ? SkipValue() : ParseNode(_rootIndex)) == false)
				return;

			SkipWhitespaces();

			if (_index == _length)
				return;

			JsonOperationResult.TrailingGarbage(_index, out *_result);
		}

		private bool ParseNode(int nodeIndex)
		{
			_depth++;

			if (_depth > _maxDepth)
			{
				JsonOperationResult.ScopeDepthLimitExceeded(_index, _maxDepth, out *_result);
				_depth--;
				return false;
			}

			SkipWhitespaces();

			if (_index >= _length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingValue(_index, out *_result);
				return false;
			}

			var result = Load(_index) switch
			{
				'{' => ParseObject(nodeIndex),
				'[' => ParseArray(nodeIndex),
				'"' => ParseString(nodeIndex),
				'n' => ParseNull(nodeIndex),
				't' or 'f' => ParseBoolean(nodeIndex),
				'-' or (>= '0' and <= '9') => ParseNumber(nodeIndex),
				_ => ReturnInvalid()
			};

			_depth--;

			return result;
		}

		#region Objects

		private bool ParseObject(int nodeIndex)
		{
			ref readonly var node = ref GetNode(nodeIndex);

			if (Hint.Unlikely(node.Type != JsonSchemaType.Object))
				return ValueMissMatch(node.Type);

			// Skip '{'
			_index++;
			SkipWhitespaces();

			if (_index >= _length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingObject(_index, out *_result);
				return false;
			}

			// Empty object
			if (Load(_index) == '}')
			{
				if (node.RequiredPropertiesCount > 0)
				{
					JsonSchemaLeaves<TUnits>.MissingRequired(_index, node, null, _result);
					return false;
				}

				_index++;
				return true;
			}

			var propertyCount = node.RequiredPropertiesCount + node.OptionalPropertiesCount;

			if (propertyCount == 0)
			{
				if (node.AllowAdditionalProperties)
					return SkipObjectProperties();

				JsonOperationResult.UndeclaredObjectKey(_index, out *_result);
				return false;
			}

			if (Hint.Unlikely(propertyCount > JsonValidationContext.PropertiesWithoutScratch))
				return ValidateWideObject(in node, propertyCount);

			// One word holds the whole seen-set
			var seen = 0ul;
			return ValidateObjectProperties(in node, &seen);
		}

		/// <summary>An object with more than 64 properties: its seen-set takes words from the context scratch.</summary>
		[MethodImpl(MethodImplOptions.NoInlining)]
		private bool ValidateWideObject(in RuntimeJsonSchemaNode node, int propertyCount)
		{
			var words = (propertyCount + 63) >> 6;

			if (_scratchUsed + words > _scratchWords)
			{
				JsonOperationResult.ScratchCapacityExceeded(_index, _scratchUsed + words, out *_result);
				return false;
			}

			var seen = _scratch + _scratchUsed;
			UnsafeUtility.MemClear(seen, words * (long)sizeof(ulong));
			_scratchUsed += words;

			var result = ValidateObjectProperties(in node, seen);

			_scratchUsed -= words;
			return result;
		}

		/// <summary>
		/// Validates the properties of an object whose first key is next. <paramref name="seen"/> has a bit per schema
		/// property (required first, then optional), all clear.
		/// </summary>
		private bool ValidateObjectProperties(in RuntimeJsonSchemaNode node, ulong* seen)
		{
			var properties = _properties + node.PropertiesStartIndex;
			var propertyCount = node.RequiredPropertiesCount + node.OptionalPropertiesCount;

			// The property after the last match: most keys come in the schema's order
			var next = 0;
			var hasScope = false;

			while (true)
			{
				SkipWhitespaces();

				if (_index >= _length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingKey(_index, out *_result);
					return false;
				}

				if (Load(_index) != '"')
				{
					JsonOperationResult.ExpectedObjectKey(_index, (char)Load(_index), out *_result);
					return false;
				}

				var keyStart = _index;
				var match = next;

				if (next < propertyCount &&
				    JsonSchemaLeaves<TUnits>.IsKeyAt(_data, _length, keyStart + 1, properties + next, _keys))
				{
					// The key and its quotes
					_index = keyStart + properties[next].KeyLength + 2;
				}
				else
				{
					_index = JsonSchemaLeaves<TUnits>.SearchKey(_data, _length, keyStart, properties, propertyCount, _keys,
						_result, out match);

					if (_index < 0)
						return false;
				}

				var childNodeIndex = -1;

				if (match >= 0)
				{
					var word = seen + (match >> 6);
					var bit = 1ul << (match & 63);

					if ((*word & bit) != 0)
					{
						JsonOperationResult.DuplicateObjectKey(keyStart, out *_result);
						return false;
					}

					*word |= bit;
					childNodeIndex = properties[match].NodeToCheck;
					next = match + 1;
				}
				else if (node.AllowAdditionalProperties == false)
				{
					JsonOperationResult.UndeclaredObjectKey(_index, out *_result);
					return false;
				}
				else if (AddUndeclaredKey(keyStart, ref hasScope) == false)
					return false;

				SkipWhitespaces();

				if (_index >= _length || Load(_index) != ':')
				{
					JsonOperationResult.ExpectedColon(_index, _index < _length ? (char)Load(_index) : '\0',
						out *_result);
					return false;
				}

				_index++;

				if (childNodeIndex < 0)
				{
					if (SkipValue() == false)
						return false;
				}
				else if (ParseNode(childNodeIndex) == false)
					return false;

				SkipWhitespaces();

				if (_index >= _length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingObject(_index, out *_result);
					return false;
				}

				switch (Load(_index))
				{
					case '}':
						_index++;

						if (JsonSchemaLeaves<TUnits>.AllRequiredSeen(seen, node.RequiredPropertiesCount) == false)
						{
							JsonSchemaLeaves<TUnits>.MissingRequired(_index, node, seen, _result);
							return false;
						}

						if (hasScope)
							_seenSet->CloseScope();

						return true;
					case ',':
						_index++;
						break;
					default:
						JsonOperationResult.InvalidObjectContinuation(_index, (char)Load(_index), out *_result);
						return false;
				}
			}
		}

		#endregion

		private bool ParseArray(int nodeIndex)
		{
			ref readonly var node = ref GetNode(nodeIndex);

			if (Hint.Unlikely(node.Type != JsonSchemaType.Array))
				return ValueMissMatch(node.Type);

			// Skip '['
			_index++;
			SkipWhitespaces();

			if (_index >= _length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingArray(_index, out *_result);
				return false;
			}

			// Empty array
			if (Load(_index) == ']')
			{
				_index++;
				return true;
			}

			var elementNodeIndex = node.ElementToCheck;

			if (Hint.Unlikely(node.EnforceUniqueElements))
				return ValidateUniqueElements(in node);

			while (true)
			{
				if ((elementNodeIndex < 0 ? SkipValue() : ParseNode(elementNodeIndex)) == false)
					return false;

				SkipWhitespaces();

				if (_index >= _length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingElement(_index, out *_result);
					return false;
				}

				switch (Load(_index))
				{
					case ']':
						_index++;
						return true;
					case ',':
						_index++;
						break;
					default:
						JsonOperationResult.InvalidArrayContinuation(_index, (char)Load(_index), out *_result);
						return false;
				}
			}
		}

		/// <summary>The elements of a <c>#unique</c> array, the first of which is next.</summary>
		[MethodImpl(MethodImplOptions.NoInlining)]
		private bool ValidateUniqueElements(in RuntimeJsonSchemaNode node)
		{
			var element = _nodes + node.ArrayElementSchemaIndex;
			var hasScope = false;
			var hasNull = false;
			var bits = 0ul;

			while (true)
			{
				// The index itself stays: the depth is checked before the whitespace is skipped
				var start = JsonScanner<TUnits>.SkipWhitespaces(_data, _length, _index);

				if (ParseNode(node.ArrayElementSchemaIndex) == false)
					return false;

				if (node.UniquePropertyIndex < 0)
				{
					if (AddElement(start, element, element->HasFewValues ? &bits : null, ref hasScope, ref hasNull) == false)
						return false;
				}
				else if (Load(start) == '{') // Not a null
				{
					var property = _properties + element->PropertiesStartIndex + node.UniquePropertyIndex;
					var key = FindMember(start, property);

					// An optional key that isn't there is fine
					if (key >= 0 && AddElement(JsonSeenValues<TUnits>.ValueAfterKey(_data, _length, key), _nodes + property->NodeIndex, null,
						    ref hasScope, ref hasNull) == false)
						return false;
				}

				SkipWhitespaces();

				if (_index >= _length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingElement(_index, out *_result);
					return false;
				}

				switch (Load(_index))
				{
					case ']':
						_index++;

						if (hasScope)
							_seenSet->CloseScope();

						return true;
					case ',':
						_index++;
						break;
					default:
						JsonOperationResult.InvalidArrayContinuation(_index, (char)Load(_index), out *_result);
						return false;
				}
			}
		}

		// The opening quote of the property's key in the valid object at "index", or -1
		private int FindMember(int index, RuntimeJsonSchemaProperty* property)
		{
			var depth = 0;

			while (true)
			{
				var c = Load(index);

				if (c == '"')
				{
					var end = JsonScanner<TUnits>.SkipString(_data, _length, index, _result);

					if (depth == 1)
					{
						var next = JsonScanner<TUnits>.SkipWhitespaces(_data, _length, end);

						if (Load(next) == ':' && JsonKeyReader<TUnits>.Equals(_data, index + 1, end - 1,
							    _keys + property->KeyOffset, property->KeyLength))
							return index;
					}

					index = end;
					continue;
				}

				if (c == '{' || c == '[')
					depth++;
				else if ((c == '}' || c == ']') && --depth == 0)
					return -1;

				index++;
			}
		}

		private bool AddElement(int start, RuntimeJsonSchemaNode* element, ulong* bits, ref bool hasScope, ref bool hasNull)
		{
			if (Load(start) == 'n')
			{
				if (hasNull)
					JsonOperationResult.DuplicateArrayElement(start, out *_result);

				var isFirst = hasNull == false;
				hasNull = true;
				return isFirst;
			}

			return (bits != null || OpenScope(start, ref hasScope)) &&
			       JsonSeenValues<TUnits>.AddValue(_data, _length, start,
				       JsonSeenValues<TUnits>.EndOfString(_data, _length, start), element, bits, _seenSet, _result);
		}

		/// <summary>A key that the schema doesn't declare and that was just read, against the others of its object.</summary>
		private bool AddUndeclaredKey(int start, ref bool hasScope)
		{
			return OpenScope(start, ref hasScope) &&
			       JsonSeenValues<TUnits>.AddKey(_data, _length, start, _index, _seenSet, _result);
		}

		private bool OpenScope(int position, ref bool hasScope)
		{
			if (hasScope)
				return true;

			hasScope = _seenSet->TryOpenScope();

			if (hasScope == false)
				JsonOperationResult.SeenCapacityExceeded(position, _seenSet->Capacity, out *_result);

			return hasScope;
		}

		#region Numbers

		private bool ParseNumber(int nodeIndex)
		{
			var node = _nodes + nodeIndex;

			if (Hint.Unlikely(node->Type != JsonSchemaType.Number))
				return ValueMissMatch(node->Type);

			var index = JsonSchemaLeaves<TUnits>.ParseNumber(_data, _length, _index, _length, node, _result);

			if (index < 0)
				return false;

			_index = index;
			return true;
		}

		#endregion

		#region Strings and literals

		private bool ParseString(int nodeIndex)
		{
			ref readonly var node = ref GetNode(nodeIndex);

			if (Hint.Unlikely(node.Type != JsonSchemaType.String))
				return ValueMissMatch(node.Type);

			var start = _index;

			if (SkipString() == false)
				return false;

			// A non-empty string is at least 3 units wide, quotes included
			if (node.CanBeEmpty == false && _index - start <= 2)
			{
				JsonOperationResult.StringIsEmpty(_index, out *_result);
				return false;
			}

			return node.HasAnyLengthBound == false ||
			       JsonStringLength<TUnits>.IsWithinLimits(_data, start, _index, node, _options, _result);
		}

		private bool ParseNull(int nodeIndex)
		{
			ref readonly var node = ref GetNode(nodeIndex);

			if (Hint.Unlikely(node.IsNullable == false))
				return ValueMissMatch(node.Type);

			return SkipNull();
		}

		private bool ParseBoolean(int nodeIndex)
		{
			ref readonly var node = ref GetNode(nodeIndex);

			if (Hint.Unlikely(node.Type != JsonSchemaType.Boolean))
				return ValueMissMatch(node.Type);

			return SkipBoolean();
		}

		private bool SkipString()
		{
			var index = JsonScanner<TUnits>.SkipString(_data, _length, _index, _result);

			if (index < 0)
				return false;

			_index = index;
			return true;
		}

		private bool SkipNull()
		{
			var index = JsonSchemaLeaves<TUnits>.SkipNull(_data, _length, _index, _result);

			if (index < 0)
				return false;

			_index = index;
			return true;
		}

		private bool SkipBoolean()
		{
			var index = JsonSchemaLeaves<TUnits>.SkipBoolean(_data, _length, _index, _result);

			if (index < 0)
				return false;

			_index = index;
			return true;
		}

		#endregion

		#region Skipping values without a schema (additional properties, #any)

		private bool SkipValue()
		{
			_depth++;

			if (_depth > _maxDepth)
			{
				JsonOperationResult.ScopeDepthLimitExceeded(_index, _maxDepth, out *_result);
				_depth--;
				return false;
			}

			SkipWhitespaces();

			if (_index >= _length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingValue(_index, out *_result);
				return false;
			}

			var result = Load(_index) switch
			{
				'{' => SkipObject(),
				'[' => SkipArray(),
				'"' => SkipString(),
				'n' => SkipNull(),
				't' or 'f' => SkipBoolean(),
				'-' or (>= '0' and <= '9') => SkipNumber(),
				_ => ReturnInvalid()
			};

			_depth--;

			return result;
		}

		private bool SkipObject()
		{
			// Skip '{'
			_index++;
			SkipWhitespaces();

			if ((uint)_index >= (uint)_length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingObject(_index, out *_result);
				return false;
			}

			// Empty object
			if (Load(_index) == '}')
			{
				_index++;
				return true;
			}

			return SkipObjectProperties();
		}

		private bool SkipObjectProperties()
		{
			var hasScope = false;

			while (true)
			{
				// Key
				SkipWhitespaces();

				if ((uint)_index >= (uint)_length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingKey(_index, out *_result);
					return false;
				}

				if (Load(_index) != '"')
				{
					JsonOperationResult.ExpectedObjectKey(_index, (char)Load(_index), out *_result);
					return false;
				}

				var keyStart = _index;

				if (SkipString() == false || AddUndeclaredKey(keyStart, ref hasScope) == false)
					return false;

				// Colon
				SkipWhitespaces();

				if ((uint)_index >= (uint)_length || Load(_index) != ':')
				{
					JsonOperationResult.ExpectedColon(_index, _index < _length ? (char)Load(_index) : '\0',
						out *_result);
					return false;
				}

				_index++;

				// Value
				if (SkipValue() == false)
					return false;

				// Comma or end of object
				SkipWhitespaces();

				if ((uint)_index >= (uint)_length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingObject(_index, out *_result);
					return false;
				}

				switch (Load(_index))
				{
					case '}':
						_index++;
						_seenSet->CloseScope();
						return true;
					case ',':
						_index++;
						break;
					default:
						JsonOperationResult.InvalidObjectContinuation(_index, (char)Load(_index), out *_result);
						return false;
				}
			}
		}

		private bool SkipArray()
		{
			// Skip '['
			_index++;
			SkipWhitespaces();

			if (_index >= _length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingArray(_index, out *_result);
				return false;
			}

			if (Load(_index) == ']')
			{
				_index++;
				return true;
			}

			while (true)
			{
				if (SkipValue() == false)
					return false;

				SkipWhitespaces();

				if (_index >= _length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingElement(_index, out *_result);
					return false;
				}

				switch (Load(_index))
				{
					case ']':
						_index++;
						return true;
					case ',':
						_index++;
						break;
					default:
						JsonOperationResult.InvalidArrayContinuation(_index, (char)Load(_index), out *_result);
						return false;
				}
			}
		}

		private bool SkipNumber()
		{
			var index = JsonScanner<TUnits>.SkipNumber(_data, _length, _index, _result);

			if (index < 0)
				return false;

			_index = index;
			return true;
		}

		#endregion

		[MethodImpl(MethodImplOptions.NoInlining)]
		private bool ValueMissMatch(JsonSchemaType nodeType)
		{
			JsonSchemaLeaves<TUnits>.ValueMissMatch(_index, nodeType, _result);
			return false;
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private bool ReturnInvalid()
		{
			JsonOperationResult.InvalidValueToken(_index, (char)Load(_index), out *_result);
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void SkipWhitespaces()
		{
			_index = JsonScanner<TUnits>.SkipWhitespaces(_data, _length, _index);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private int Load(int index) => default(TUnits).Load(_data, index);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private ref readonly RuntimeJsonSchemaNode GetNode(int index) => ref _nodes[index];
	}
}
