using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Compiler;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Saesentsessis.Json.Schema.Validation.Core.Duplicates;
using Saesentsessis.Json.Schema.Validation.Core.Structure;
using Unity.Burst.CompilerServices;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Json.Schema.Validation.Core.Validators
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
	internal unsafe partial struct TwoStageSchemaValidator<TUnits, TSource>
		where TUnits : struct, ICodeUnits
		where TSource : struct, IStructuralSource<TUnits>
	{
		// Container kinds. The object kinds come first, so "kind <= SkipObjectFrame" is "an object"
		private const byte SchemaObjectFrame = 0;
		private const byte WideObjectFrame = 1;
		private const byte SkipObjectFrame = 2;
		private const byte SkipArrayFrame = 3;

		// These have an element schema: "kind >= SchemaArrayFrame"
		private const byte SchemaArrayFrame = 4;
		private const byte UniqueArrayFrame = 5;
		private const byte UniqueKeyArrayFrame = 6;

		private readonly byte* _data;
		private readonly int _length;
		private readonly JsonOperationResult* _result;
		private readonly RuntimeJsonSchemaNode* _nodes;
		private readonly RuntimeJsonSchemaProperty* _properties;
		private readonly byte* _keys;
		private readonly byte* _keyTables;
		private readonly int _rootIndex;
		private readonly JsonValidationOptions _options;
		private readonly int _maxDepth;
		private readonly ulong* _scratch;
		private readonly int _scratchWords;
		private readonly JsonSchemaFrame* _frames;
		private readonly JsonSeenSet* _seenSet;

		/// <param name="stack">
		/// <paramref name="maxDepth"/> frames of <see cref="JsonValidationContext.FrameBytes"/> (the context's).
		/// </param>
		/// <param name="scratch">Seen-set words for objects wider than
		/// <see cref="JsonValidationContext.PropertiesWithoutScratch"/> properties (may be null).</param>
		/// <param name="scratchWords">Words at <paramref name="scratch"/>.</param>
		/// <param name="seenSet">For undeclared keys and <c>#unique</c> arrays. Empty, and only left so after a success.</param>
		public TwoStageSchemaValidator(byte* data, int length, in JsonSchemaView schema, JsonValidationOptions options,
			int maxDepth, byte* stack, ulong* scratch, int scratchWords, JsonSeenSet* seenSet, JsonOperationResult* result)
		{
			_data = data;
			_length = length;
			_result = result;
			_nodes = schema.Nodes;
			_properties = schema.Properties;
			_keys = schema.Keys;
			_keyTables = schema.KeyTables;
			_rootIndex = schema.RootToCheck;
			_options = options;
			_maxDepth = maxDepth;
			_scratch = scratch;
			_scratchWords = scratchWords;
			_frames = (JsonSchemaFrame*)stack;
			_seenSet = seenSet;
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

			_seenSet->Remembered.Forget();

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
				if ((_options & JsonValidationOptions.AllowEmpty) == 0)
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
				else
				{
					if (node->CanBeEmpty == false && units.Load(data, start + 1) == '"')
					{
						JsonOperationResult.StringIsEmpty(start + 2, out *result);
						return;
					}

					// Stage 1 gives the next token, not the closing quote
					end = -1;
				}

				if (Hint.Unlikely(node->HasAnyLengthBound))
				{
					if (end < 0)
						end = JsonTextSearch<TUnits>.AfterQuoteBefore(data, position);

					if (JsonStringLength<TUnits>.IsWithinLimits(data, start, end, *node, _options, result) == false)
						return;
				}

				goto AfterValue;
			}

			if (JsonScanner<TUnits>.IsDigit(c) || c == '-')
			{
				if (Hint.Unlikely(node->Type != JsonSchemaType.Number))
					goto Mismatch;

				if (JsonScanner<TUnits>.UsesNextStructural && node->IsWholeNumber == false)
				{
					end = position;
					position = Position(source.Next());
					end = JsonSchemaLeaves<TUnits>.ParseNumber(data, length, end, position, node, result);

					if (end < 0)
						return;

					goto AfterToken;
				}

				end = JsonSchemaLeaves<TUnits>.ParseNumber(data, length, position, length, node, result);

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
						JsonSchemaLeaves<TUnits>.MissingRequired(position, *node, null, result);
						return;
					}

					position = Position(source.Next());
					goto AfterValue;
				}

				var propertyCount = node->RequiredPropertiesCount + node->OptionalPropertiesCount;

				// Still the kind of the container around it
				var flags = (byte)(kind == UniqueKeyArrayFrame ? JsonSchemaFrame.IsUniqueElement : 0);

				if (propertyCount == 0)
				{
					if (node->AllowAdditionalProperties == false)
					{
						JsonOperationResult.UndeclaredObjectKey(position, out *result);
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

					frames[depth] = new JsonSchemaFrame { NodeIndex = valueNode, Kind = WideObjectFrame, Flags = flags };
					kind = WideObjectFrame;
				}
				else
				{
					frames[depth] = new JsonSchemaFrame { NodeIndex = valueNode, Kind = SchemaObjectFrame, Flags = flags };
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

				frames[depth] = new JsonSchemaFrame { NodeIndex = valueNode, Kind = SchemaArrayFrame };
				kind = SchemaArrayFrame;

				if (Hint.Unlikely(node->EnforceUniqueElements))
				{
					kind = node->UniquePropertyIndex < 0 ? UniqueArrayFrame : UniqueKeyArrayFrame;
					frames[depth].Kind = kind;
					_seenSet->ElementStart = position;
				}

				container = node;
				depth++;

				if (Hint.Unlikely(depth >= maxDepth))
				{
					JsonOperationResult.ScopeDepthLimitExceeded(position, maxDepth, out *result);
					return;
				}

				valueNode = node->ElementToCheck;
				goto Value;
			}

			if (c == 'n')
			{
				if (Hint.Unlikely(node->IsNullable == false))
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
				if (JsonScanner<TUnits>.UsesNextStructural)
				{
					end = position;
					position = Position(source.Next());
					end = JsonScanner<TUnits>.SkipNumber(data, length, end, position, result);

					if (end < 0)
						return;

					goto AfterToken;
				}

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

			start = position;
			valueNode = MatchKey(position, container, seen, frames + depth - 1);

			if (valueNode < -1)
				return;

			// The key is valid, so stage 1 agrees on where it ends: the next structural follows it
			position = Position(source.Next());

			if (Hint.Unlikely(valueNode < 0))
				goto UndeclaredKey;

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

			// start: a key that the schema doesn't declare; position: the token after it
			UndeclaredKey:
			if (AddUndeclaredKey(start, position, frames + depth - 1) == false)
				return;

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

			// The same, with position already at the next structural
			AfterToken:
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
						JsonSchemaLeaves<TUnits>.MissingRequired(position + 1, *container, seen, result);
						return;
					}

					if (Hint.Unlikely(frames[depth - 1].Flags != 0) && CloseFlagged(frames + depth - 1) == false)
						return;

					goto Close;
				}

				JsonOperationResult.InvalidObjectContinuation(position, (char)c, out *result);
				return;
			}

			if (Hint.Unlikely(kind >= UniqueArrayFrame) && AfterUniqueElement(position, frames + depth - 1) == false)
				return;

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

				valueNode = kind >= SchemaArrayFrame ? container->ElementToCheck : -1;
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
		/// <paramref name="seen"/>. Returns the property's node, -1 for an undeclared key (skip mode), or -2 after
		/// writing the error. The text of the property after the last match
		/// (<see cref="JsonSchemaFrame.NextProperty"/> of <paramref name="frame"/>) is compared with the input first;
		/// only if it differs is the key searched for (<see cref="FindKey"/>).
		/// </summary>
		/// <remarks>Not inlined: inlined, the key loop and the property search keep the walker's own state out of
		/// registers (measured: object-heavy input 7% slower than step 3 inlined, on par out of line). Number parsing
		/// stays inline: out of line it cost integer arrays their 23% gain.</remarks>
		[MethodImpl(MethodImplOptions.NoInlining)]
		private int MatchKey(int start, RuntimeJsonSchemaNode* container, ulong* seen, JsonSchemaFrame* frame)
		{
			var properties = _properties + container->PropertiesStartIndex;
			var match = (int)frame->NextProperty;

			if (match >= container->RequiredPropertiesCount + container->OptionalPropertiesCount ||
			    JsonSchemaLeaves<TUnits>.IsKeyAt(_data, _length, start + 1, properties + match, _keys) == false)
			{
				match = FindKey(start, container);

				if (match < 0)
					return match;
			}

			frame->NextProperty = (ushort)(match + 1);

			var word = seen + (match >> 6);
			var bit = 1ul << (match & 63);

			if ((*word & bit) != 0)
			{
				JsonOperationResult.DuplicateObjectKey(start, out *_result);
				return -2;
			}

			*word |= bit;

			if (Hint.Unlikely((frame->Flags & JsonSchemaFrame.IsUniqueElement) != 0))
				NoteUniqueKey(start, match, frame - 1);

			var node = properties[match].NodeToCheck;

			if (Hint.Likely(node >= 0))
				return node;

			// #any goes the way of an undeclared key, up to AddUndeclaredKey. Any check for it in Run made the code of all other values
			// slower (3-4% on a Cortex-A55): the compiler joined them with skip mode
			frame->Flags |= JsonSchemaFrame.IsAnyValue;
			return -1;
		}

		// The key a #unique(key) array compares: its value is read when the object closes
		[MethodImpl(MethodImplOptions.NoInlining)]
		private void NoteUniqueKey(int start, int match, JsonSchemaFrame* array)
		{
			if (_nodes[array->NodeIndex].UniquePropertyIndex == match)
				array->Seen = (ulong)start + 1;
		}

		/// <summary>
		/// The element of a <c>#unique</c> array that just ended: compares it, unless that is done at the end of its object,
		/// and gets ready for what follows at <paramref name="position"/>. False after writing the error.
		/// </summary>
		[MethodImpl(MethodImplOptions.NoInlining)]
		private bool AfterUniqueElement(int position, JsonSchemaFrame* frame)
		{
			if (frame->Kind == UniqueArrayFrame && AddElement(position, frame) == false)
				return false;

			if (position >= _length)
				return true;

			var c = default(TUnits).Load(_data, position);

			if (c == ']' && (frame->Flags & JsonSchemaFrame.HasScope) != 0)
				_seenSet->CloseScope();

			if (c == ',')
				_seenSet->ElementStart = JsonTextSearch<TUnits>.SkipWhitespaces(_data, _length, position + 1);

			return true;
		}

		private bool AddElement(int next, JsonSchemaFrame* frame)
		{
			var node = _nodes + _nodes[frame->NodeIndex].ArrayElementSchemaIndex;
			var start = _seenSet->ElementStart;

			if (default(TUnits).Load(_data, start) == 'n')
				return AddNull(start, frame);

			// Only a string has a quote to find
			var end = node->Type == JsonSchemaType.String ? JsonTextSearch<TUnits>.AfterQuoteBefore(_data, next) : start;

			if (node->HasFewValues)
				return JsonSeenValues<TUnits>.AddValue(_data, _length, start, end, node, &frame->Seen, _seenSet, _result);

			return OpenScope(start, frame) &&
			       JsonSeenValues<TUnits>.AddValue(_data, _length, start, end, node, null, _seenSet, _result);
		}

		// Not in the set: a number can have any value there
		private bool AddNull(int start, JsonSchemaFrame* array)
		{
			if ((array->Flags & JsonSchemaFrame.HasNull) != 0)
			{
				JsonOperationResult.DuplicateArrayElement(start, out *_result);
				return false;
			}

			array->Flags |= JsonSchemaFrame.HasNull;
			return true;
		}

		/// <summary>The end of an object whose <see cref="JsonSchemaFrame.Flags"/> aren't 0. False after writing the error.</summary>
		[MethodImpl(MethodImplOptions.NoInlining)]
		private bool CloseFlagged(JsonSchemaFrame* frame)
		{
			// Before anything is added to the scope of the array around it
			if ((frame->Flags & JsonSchemaFrame.HasScope) != 0)
			{
				if (CanBeRemembered(frame))
					_seenSet->RememberObject((int)(frame->Seen >> 32));

				_seenSet->CloseScope();
			}

			if ((frame->Flags & JsonSchemaFrame.IsUniqueElement) == 0)
				return true;

			var array = frame - 1;

			// An optional key that isn't there
			if (array->Seen == 0)
				return true;

			var start = JsonSeenValues<TUnits>.ValueAfterKey(_data, _length, (int)(array->Seen - 1));
			var property = _properties + _nodes[frame->NodeIndex].PropertiesStartIndex +
			               _nodes[array->NodeIndex].UniquePropertyIndex;

			array->Seen = 0;

			if (default(TUnits).Load(_data, start) == 'n')
				return AddNull(start, array);

			return OpenScope(start, array) && JsonSeenValues<TUnits>.AddValue(_data, _length, start,
				JsonSeenValues<TUnits>.EndOfString(_data, _length, start), _nodes + property->NodeIndex, null, _seenSet, _result);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private bool OpenScope(int position, JsonSchemaFrame* frame)
		{
			if ((frame->Flags & JsonSchemaFrame.HasScope) != 0)
				return true;

			if (_seenSet->TryOpenScope() == false)
			{
				JsonOperationResult.SeenCapacityExceeded(position, _seenSet->Capacity, out *_result);
				return false;
			}

			frame->Flags |= JsonSchemaFrame.HasScope;
			return true;
		}

		/// <summary>
		/// Index of the property of <paramref name="container"/> whose key is at <paramref name="start"/>, -1 for an additional
		/// property, or -2 after writing the error. The object's table is asked first (<see cref="SchemaKeyTables"/>); only if
		/// it can't tell is the key read (<see cref="SearchKey"/>).
		/// </summary>
		/// <remarks>Not inlined: it would cost <see cref="MatchKey"/> more registers on the way every key in order takes. The
		/// call at its end is a jump, so it saves none itself.</remarks>
		[MethodImpl(MethodImplOptions.NoInlining)]
		private int FindKey(int start, RuntimeJsonSchemaNode* container)
		{
			if (_keyTables != null)
			{
				var table = _keyTables + (long)container->PropertiesStartIndex * SchemaKeyTables.BytesPerProperty;
				var found = JsonSchemaLeaves<TUnits>.FindByTable(_properties + container->PropertiesStartIndex,
					container->RequiredPropertiesCount + container->OptionalPropertiesCount, _keys, table, _data, _length,
					start + 1);

				if (found >= 0)
					return found;

				if (found == JsonSchemaLeaves<TUnits>.UndeclaredKey && container->AllowAdditionalProperties)
					return -1;
			}

			return SearchKey(start, container);
		}

		/// <summary><see cref="FindKey"/> without the table: the key is read, hashed and searched for.</summary>
		[MethodImpl(MethodImplOptions.NoInlining)]
		private int SearchKey(int start, RuntimeJsonSchemaNode* container)
		{
			var end = JsonSchemaLeaves<TUnits>.SearchKey(_data, _length, start, _properties + container->PropertiesStartIndex,
				container->RequiredPropertiesCount + container->OptionalPropertiesCount, _keys, _result, out var match);

			if (end < 0)
				return -2;

			if (match >= 0 || container->AllowAdditionalProperties)
				return match;

			JsonOperationResult.UndeclaredObjectKey(end, out *_result);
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
