using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Runtime;
using Saesentsessis.Json.Schema.Utils;
using Unity.Burst.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Validation.Core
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
		private readonly int _rootIndex;
		private readonly bool _canBeEmpty;
		private readonly int _maxDepth;
		private readonly ulong* _scratch;
		private readonly int _scratchWords;

		private int _depth;
		private int _index;
		private int _scratchUsed;

		/// <param name="scratch">Seen-set words for objects wider than
		/// <see cref="JsonValidationContext.PropertiesWithoutScratch"/> properties (may be null).</param>
		/// <param name="scratchWords">Words at <paramref name="scratch"/>.</param>
		public SchemaValidator(byte* data, int length, in JsonSchemaView schema, bool canBeEmpty, int maxDepth,
			ulong* scratch, int scratchWords, JsonOperationResult* result)
		{
			_scratch = scratch;
			_scratchWords = scratchWords;
			_scratchUsed = 0;
			_data = data;
			_length = length;
			_result = result;
			_nodes = schema.Nodes;
			_properties = schema.Properties;
			_rootIndex = schema.RootIndex;
			_canBeEmpty = canBeEmpty;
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
				if (_canBeEmpty == false)
					JsonOperationResult.EmptyStream(_index, out *_result);

				return;
			}

			// Any root value is allowed
			if (ParseNode(_rootIndex) == false)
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
					JsonOperationResult.MissingRequiredFields(_index, out *_result);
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

				JsonOperationResult.InvalidObjectSchema(_index, out *_result);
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
				var keyEnd = JsonSchemaLeaves<TUnits>.ExtractKey(_data, _length, _index, _result, out var hash);

				if (keyEnd < 0)
					return false;

				_index = keyEnd;

				var match = JsonSchemaLeaves<TUnits>.FindProperty(properties, propertyCount, hash);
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
					childNodeIndex = properties[match].NodeIndex;
				}
				else if (node.AllowAdditionalProperties == false)
				{
					JsonOperationResult.InvalidObjectSchema(_index, out *_result);
					return false;
				}

				SkipWhitespaces();

				if (_index >= _length || Load(_index) != ':')
				{
					JsonOperationResult.ExpectedColon(_index, _index < _length ? (char)Load(_index) : '\0',
						out *_result);
					return false;
				}

				_index++;

				if (childNodeIndex == -1)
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

						if (JsonSchemaLeaves<TUnits>.AllRequiredSeen(seen, node.RequiredPropertiesCount))
							return true;

						JsonOperationResult.MissingRequiredFields(_index, out *_result);
						return false;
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

			var elementNodeIndex = node.ArrayElementSchemaIndex;

			// Uniqueness can't be validated yet: say so explicitly
			if (node.EnforceUniqueElements)
			{
				JsonOperationResult.UnsupportedOperation(_index, out *_result);
				return false;
			}

			while (true)
			{
				if (ParseNode(elementNodeIndex) == false)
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

		#region Numbers

		private bool ParseNumber(int nodeIndex)
		{
			var node = _nodes + nodeIndex;

			if (Hint.Unlikely(node->Type != JsonSchemaType.Number))
				return ValueMissMatch(node->Type);

			var index = JsonSchemaLeaves<TUnits>.ParseNumber(_data, _length, _index, node, _result);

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
			if (node.CanBeEmpty || _index - start > 2)
				return true;

			JsonOperationResult.StringIsEmpty(_index, out *_result);
			return false;
		}

		private bool ParseNull(int nodeIndex)
		{
			ref readonly var node = ref GetNode(nodeIndex);

			if (Hint.Unlikely(node.Type != JsonSchemaType.Null))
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

		#region Skipping values without a schema (additional properties)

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

				if (SkipString() == false)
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
