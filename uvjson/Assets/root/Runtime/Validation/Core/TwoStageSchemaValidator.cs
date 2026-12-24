using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Runtime;
using Unity.Burst.CompilerServices;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Json.Schema.Validation.Core
{
	/// <summary>
	/// JSON schema validation in two stages: stage 1 (<see cref="JsonStructuralStream{TUnits}"/>) finds the structural
	/// units, and this stage 2 walks them against the schema with a state machine and an explicit stack of frames
	/// instead of recursion. Created on the stack of a <see cref="JsonValidator"/> call.
	/// </summary>
	/// <remarks>
	/// <para>Same verdicts, error codes and positions as <see cref="SchemaValidator{TUnits}"/>; the differential tests
	/// hold it to that. The leaf checks are the same functions (<see cref="JsonSchemaLeaves{TUnits}"/>,
	/// <see cref="JsonScanner{TUnits}"/>), and positions that aren't structurals are derived as in
	/// <see cref="TwoStageStructuralValidator{TUnits,TSource}"/>.</para>
	/// <para>Values the schema doesn't describe (additional properties of a <c>#flexible</c> object) are walked in
	/// skip mode, which follows the scalar validator's <c>SkipValue</c>: any string as a key, and the literal errors of
	/// schema validation.</para>
	/// </remarks>
	internal unsafe struct TwoStageSchemaValidator<TUnits, TSource>
		where TUnits : struct, ICodeUnits
		where TSource : struct, IStructuralSource<TUnits>
	{
		// Container kinds. The object kinds come first, so "kind <= SkipObjectFrame" is "an object"
		private const byte SchemaObjectFrame = 0;
		private const byte WideObjectFrame = 1;
		private const byte SkipObjectFrame = 2;
		private const byte SchemaArrayFrame = 3;
		private const byte SkipArrayFrame = 4;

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
		private readonly JsonSchemaFrame* _frames;

		/// <param name="stack">
		/// <paramref name="maxDepth"/> frames of <see cref="JsonValidationContext.FrameBytes"/> (the context's).
		/// </param>
		/// <param name="scratch">Seen-set words for objects wider than
		/// <see cref="JsonValidationContext.PropertiesWithoutScratch"/> properties (may be null).</param>
		/// <param name="scratchWords">Words at <paramref name="scratch"/>.</param>
		public TwoStageSchemaValidator(byte* data, int length, in JsonSchemaView schema, bool canBeEmpty, int maxDepth,
			byte* stack, ulong* scratch, int scratchWords, JsonOperationResult* result)
		{
			_data = data;
			_length = length;
			_result = result;
			_nodes = schema.Nodes;
			_properties = schema.Properties;
			_rootIndex = schema.RootIndex;
			_canBeEmpty = canBeEmpty;
			_maxDepth = maxDepth;
			_scratch = scratch;
			_scratchWords = scratchWords;
			_frames = (JsonSchemaFrame*)stack;
		}

		/// <remarks>Writes failures only: <c>*result</c> must hold
		/// <see cref="JsonOperationResult.Succeeded"/> on entry (<see cref="JsonValidator"/> sets it).</remarks>
		[SkipLocalsInit]
		public void Run()
		{
			// Locals, not fields: a write through the result pointer could alias the fields
			var data = _data;
			var length = _length;
			var result = _result;
			var nodes = _nodes;
			var maxDepth = _maxDepth;
			var frames = _frames;
			var units = default(TUnits);

			var tail = stackalloc byte[JsonBlockReader<TUnits>.TailBufferBytes];
			var window = stackalloc uint[JsonStructuralStream<TUnits>.WindowEntries];
			var stream = new JsonStructuralStream<TUnits>(data, length, tail, units.ByteOrderMarkUnits(data, length));
			var source = default(TSource);
			source.Initialize(&stream, window, length);

			// The open container: its depth, kind, node and seen-set
			var depth = 0;
			byte kind = 0;
			RuntimeJsonSchemaNode* container = null;
			ulong* seen = null;
			var scratchUsed = 0;

			// The value at position: its schema node, or -1 in skip mode
			int valueNode;
			RuntimeJsonSchemaNode* node;
			uint entry;
			int position;
			int start;
			int end;
			int c;

			position = Position(source.Next());

			if (position >= length)
			{
				// Empty or whitespace-only input
				if (_canBeEmpty == false)
					JsonOperationResult.EmptyStream(position, out *result);

				return;
			}

			// Any root value is allowed; it is depth 1
			valueNode = _rootIndex;

			// position: the first unit of a value, already checked against the depth limit
			Value:
			c = units.Load(data, position);

			if (valueNode < 0)
				goto SkipValue;

			node = nodes + valueNode;

			if (c == '"')
			{
				if (Hint.Unlikely(node->Type != JsonSchemaType.String))
					goto Mismatch;

				start = position;
				entry = source.Next();
				position = Position(entry);

				if (Hint.Unlikely(NeedsScalarString(entry, length)))
				{
					end = JsonScanner<TUnits>.SkipString(data, length, start, result);

					if (end < 0)
						return;

					// A non-empty string is at least 3 units wide, quotes included
					if (node->CanBeEmpty == false && end - start <= 2)
					{
						JsonOperationResult.StringIsEmpty(end, out *result);
						return;
					}
				}
				else if (node->CanBeEmpty == false && units.Load(data, start + 1) == '"')
				{
					JsonOperationResult.StringIsEmpty(start + 2, out *result);
					return;
				}

				goto AfterValue;
			}

			if (JsonScanner<TUnits>.IsDigit(c) || c == '-')
			{
				if (Hint.Unlikely(node->Type != JsonSchemaType.Number))
					goto Mismatch;

				end = JsonSchemaLeaves<TUnits>.ParseNumber(data, length, position, node, result);

				if (end < 0)
					return;

				goto AfterScalar;
			}

			if (c == '{')
			{
				if (Hint.Unlikely(node->Type != JsonSchemaType.Object))
					goto Mismatch;

				position = Position(source.Next());

				if (position >= length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingObject(position, out *result);
					return;
				}

				// Empty object: nothing to push
				if (units.Load(data, position) == '}')
				{
					if (node->RequiredPropertiesCount > 0)
					{
						JsonOperationResult.MissingRequiredFields(position, out *result);
						return;
					}

					position = Position(source.Next());
					goto AfterValue;
				}

				var propertyCount = node->RequiredPropertiesCount + node->OptionalPropertiesCount;

				if (propertyCount == 0)
				{
					if (node->AllowAdditionalProperties == false)
					{
						JsonOperationResult.InvalidObjectSchema(position, out *result);
						return;
					}

					// Any keys at all: the whole object is skip mode
					frames[depth] = new JsonSchemaFrame { NodeIndex = -1, Kind = SkipObjectFrame };
					kind = SkipObjectFrame;
					depth++;
					goto SkipKey;
				}

				if (Hint.Unlikely(propertyCount > JsonValidationContext.PropertiesWithoutScratch))
				{
					// Wider objects take their seen-set from the scratch, stacked by nesting
					var words = (propertyCount + 63) >> 6;

					if (scratchUsed + words > _scratchWords)
					{
						JsonOperationResult.ScratchCapacityExceeded(position, scratchUsed + words, out *result);
						return;
					}

					seen = _scratch + scratchUsed;
					UnsafeUtility.MemClear(seen, words * (long)sizeof(ulong));
					scratchUsed += words;

					frames[depth] = new JsonSchemaFrame { NodeIndex = valueNode, Kind = WideObjectFrame };
					kind = WideObjectFrame;
				}
				else
				{
					frames[depth] = new JsonSchemaFrame { NodeIndex = valueNode, Kind = SchemaObjectFrame };
					seen = &frames[depth].Seen;
					kind = SchemaObjectFrame;
				}

				container = node;
				depth++;
				goto SchemaKey;
			}

			if (c == '[')
			{
				if (Hint.Unlikely(node->Type != JsonSchemaType.Array))
					goto Mismatch;

				position = Position(source.Next());

				if (position >= length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingArray(position, out *result);
					return;
				}

				// Empty array: nothing to push
				if (units.Load(data, position) == ']')
				{
					position = Position(source.Next());
					goto AfterValue;
				}

				// Uniqueness can't be validated yet: say so explicitly
				if (node->EnforceUniqueElements)
				{
					JsonOperationResult.UnsupportedOperation(position, out *result);
					return;
				}

				frames[depth] = new JsonSchemaFrame { NodeIndex = valueNode, Kind = SchemaArrayFrame };
				kind = SchemaArrayFrame;
				container = node;
				depth++;

				if (Hint.Unlikely(depth >= maxDepth))
				{
					JsonOperationResult.ScopeDepthLimitExceeded(position, maxDepth, out *result);
					return;
				}

				valueNode = node->ArrayElementSchemaIndex;
				goto Value;
			}

			if (c == 'n')
			{
				if (Hint.Unlikely(node->Type != JsonSchemaType.Null))
					goto Mismatch;

				end = JsonSchemaLeaves<TUnits>.SkipNull(data, length, position, result);

				if (end < 0)
					return;

				goto AfterScalar;
			}

			if (c == 't' || c == 'f')
			{
				if (Hint.Unlikely(node->Type != JsonSchemaType.Boolean))
					goto Mismatch;

				end = JsonSchemaLeaves<TUnits>.SkipBoolean(data, length, position, result);

				if (end < 0)
					return;

				goto AfterScalar;
			}

			JsonOperationResult.InvalidValueToken(position, (char)c, out *result);
			return;

			Mismatch:
			JsonSchemaLeaves<TUnits>.ValueMissMatch(position, node->Type, result);
			return;

			// A value the schema doesn't describe: structure only
			SkipValue:
			if (c == '"')
			{
				start = position;
				entry = source.Next();
				position = Position(entry);

				if (Hint.Unlikely(NeedsScalarString(entry, length)) &&
				    JsonScanner<TUnits>.SkipString(data, length, start, result) < 0)
					return;

				goto AfterValue;
			}

			if (JsonScanner<TUnits>.IsDigit(c) || c == '-')
			{
				end = JsonScanner<TUnits>.SkipNumber(data, length, position, result);

				if (end < 0)
					return;

				goto AfterScalar;
			}

			if (c == '{')
			{
				position = Position(source.Next());

				if (position >= length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingObject(position, out *result);
					return;
				}

				if (units.Load(data, position) == '}')
				{
					position = Position(source.Next());
					goto AfterValue;
				}

				frames[depth] = new JsonSchemaFrame { NodeIndex = -1, Kind = SkipObjectFrame };
				kind = SkipObjectFrame;
				depth++;
				goto SkipKey;
			}

			if (c == '[')
			{
				position = Position(source.Next());

				if (position >= length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingArray(position, out *result);
					return;
				}

				if (units.Load(data, position) == ']')
				{
					position = Position(source.Next());
					goto AfterValue;
				}

				frames[depth] = new JsonSchemaFrame { NodeIndex = -1, Kind = SkipArrayFrame };
				kind = SkipArrayFrame;
				depth++;

				if (Hint.Unlikely(depth >= maxDepth))
				{
					JsonOperationResult.ScopeDepthLimitExceeded(position, maxDepth, out *result);
					return;
				}

				goto Value;
			}

			if (c == 'n')
			{
				end = JsonSchemaLeaves<TUnits>.SkipNull(data, length, position, result);

				if (end < 0)
					return;

				goto AfterScalar;
			}

			if (c == 't' || c == 'f')
			{
				end = JsonSchemaLeaves<TUnits>.SkipBoolean(data, length, position, result);

				if (end < 0)
					return;

				goto AfterScalar;
			}

			JsonOperationResult.InvalidValueToken(position, (char)c, out *result);
			return;

			// position: where a key of the schema object `container` should start
			SchemaKey:
			if (position >= length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingKey(position, out *result);
				return;
			}

			c = units.Load(data, position);

			if (c != '"')
			{
				JsonOperationResult.ExpectedObjectKey(position, (char)c, out *result);
				return;
			}

			valueNode = MatchKey(data, length, position, container, _properties, seen, frames + depth - 1, result);

			if (valueNode < -1)
				return;

			// The key is an identifier, so stage 1 agrees on where it ends: the next structural follows it
			position = Position(source.Next());
			goto Colon;

			// position: where a key of a skip-mode object should start
			SkipKey:
			if (position >= length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingKey(position, out *result);
				return;
			}

			c = units.Load(data, position);

			if (c != '"')
			{
				JsonOperationResult.ExpectedObjectKey(position, (char)c, out *result);
				return;
			}

			start = position;
			entry = source.Next();
			position = Position(entry);

			if (Hint.Unlikely(NeedsScalarString(entry, length)) &&
			    JsonScanner<TUnits>.SkipString(data, length, start, result) < 0)
				return;

			valueNode = -1;

			// position: the token after a key; valueNode: the schema of the value to come
			Colon:
			if (position >= length || units.Load(data, position) != ':')
			{
				JsonOperationResult.ExpectedColon(position, position < length ? (char)units.Load(data, position) : '\0',
					out *result);
				return;
			}

			// The scalar validator checks the value's depth right after the ':', before skipping whitespace
			if (Hint.Unlikely(depth >= maxDepth))
			{
				JsonOperationResult.ScopeDepthLimitExceeded(position + 1, maxDepth, out *result);
				return;
			}

			position = Position(source.Next());

			if (position >= length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingValue(position, out *result);
				return;
			}

			goto Value;

			// end: the unit after a number or literal (see TwoStageStructuralValidator)
			AfterScalar:
			position = Position(source.Next());

			if (end != position && end < length && JsonScanner<TUnits>.IsWhitespace(units.Load(data, end)) == false)
				position = end;

			// position: the token after a value inside the open container (or after the root)
			AfterValue:
			if (depth == 0)
			{
				// The root is done: only whitespace may follow
				if (position < length)
					JsonOperationResult.TrailingGarbage(position, out *result);

				return;
			}

			if (kind <= SkipObjectFrame)
			{
				if (position >= length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingObject(position, out *result);
					return;
				}

				c = units.Load(data, position);

				if (c == ',')
				{
					position = Position(source.Next());

					if (kind == SkipObjectFrame)
						goto SkipKey;

					goto SchemaKey;
				}

				if (c == '}')
				{
					// The scalar validator reports this after consuming the '}'
					if (kind != SkipObjectFrame &&
					    JsonSchemaLeaves<TUnits>.AllRequiredSeen(seen, container->RequiredPropertiesCount) == false)
					{
						JsonOperationResult.MissingRequiredFields(position + 1, out *result);
						return;
					}

					goto Close;
				}

				JsonOperationResult.InvalidObjectContinuation(position, (char)c, out *result);
				return;
			}

			if (position >= length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingElement(position, out *result);
				return;
			}

			c = units.Load(data, position);

			if (c == ',')
			{
				// Checked right after the ',', before skipping whitespace, as in the scalar validator
				if (Hint.Unlikely(depth >= maxDepth))
				{
					JsonOperationResult.ScopeDepthLimitExceeded(position + 1, maxDepth, out *result);
					return;
				}

				position = Position(source.Next());

				if (position >= length)
				{
					JsonOperationResult.UnexpectedEndWhileParsingValue(position, out *result);
					return;
				}

				valueNode = kind == SchemaArrayFrame ? container->ArrayElementSchemaIndex : -1;
				goto Value;
			}

			if (c == ']')
				goto Close;

			JsonOperationResult.InvalidArrayContinuation(position, (char)c, out *result);
			return;

			// position: the '}' or ']' closing the open container
			Close:
			if (kind == WideObjectFrame)
				scratchUsed -= Words(container);

			depth--;
			position = Position(source.Next());

			if (depth > 0)
			{
				var frame = frames + depth - 1;

				kind = frame->Kind;
				container = nodes + frame->NodeIndex;
				seen = kind == WideObjectFrame ? _scratch + scratchUsed - Words(container) : &frame->Seen;
			}

			goto AfterValue;
		}

		/// <summary>
		/// The key at <paramref name="start"/> against the properties of <paramref name="container"/>, marking it in
		/// <paramref name="seen"/>. Returns the property's node, -1 for an additional property (skip mode), or -2 after
		/// writing the error. The property after the last one matched (<see cref="JsonSchemaFrame.NextProperty"/> of
		/// <paramref name="frame"/>) is compared first, the rest searched only if it misses.
		/// </summary>
		/// <remarks>Not inlined: inlined, the key loop and the property search keep the walker's own state out of
		/// registers (measured: object-heavy input 7% slower than step 3 inlined, on par out of line). Number parsing
		/// stays inline: out of line it cost integer arrays their 23% gain.</remarks>
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static int MatchKey(byte* data, int length, int start, RuntimeJsonSchemaNode* container,
			RuntimeJsonSchemaProperty* allProperties, ulong* seen, JsonSchemaFrame* frame, JsonOperationResult* result)
		{
			var end = JsonSchemaLeaves<TUnits>.ExtractKey(data, length, start, result, out var hash);

			if (end < 0)
				return -2;

			var properties = allProperties + container->PropertiesStartIndex;
			var count = container->RequiredPropertiesCount + container->OptionalPropertiesCount;
			var match = (int)frame->NextProperty;

			if (match >= count || properties[match].Equals(hash) == false)
				match = JsonSchemaLeaves<TUnits>.FindProperty(properties, count, hash);

			if (match >= 0)
			{
				frame->NextProperty = (ushort)(match + 1);

				var word = seen + (match >> 6);
				var bit = 1ul << (match & 63);

				if ((*word & bit) != 0)
				{
					JsonOperationResult.DuplicateObjectKey(start, out *result);
					return -2;
				}

				*word |= bit;
				return properties[match].NodeIndex;
			}

			if (container->AllowAdditionalProperties)
				return -1;

			JsonOperationResult.InvalidObjectSchema(end, out *result);
			return -2;
		}

		// Seen-set words of a wide object
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int Words(RuntimeJsonSchemaNode* node)
		{
			return (node->RequiredPropertiesCount + node->OptionalPropertiesCount + 63) >> 6;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int Position(uint entry) => (int)(entry & JsonStructuralStream<TUnits>.PositionMask);

		// See TwoStageStructuralValidator: a flagged string holds an escape, one at the end of input may be unterminated
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool NeedsScalarString(uint entry, int length)
		{
			return (entry & JsonStructuralStream<TUnits>.EscapeFlag) != 0 || Position(entry) >= length;
		}
	}
}
