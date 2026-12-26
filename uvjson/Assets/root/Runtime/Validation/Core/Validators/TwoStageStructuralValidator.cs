using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Saesentsessis.Json.Schema.Validation.Core.Structure;
using Unity.Burst.CompilerServices;

namespace Saesentsessis.Json.Schema.Validation.Core.Validators
{
	/// <summary>
	/// Structural JSON validation in two stages: stage 1 (<see cref="JsonStructuralStream{TUnits}"/>) finds the
	/// structural units a block at a time, and this stage 2 walks them with a state machine and an explicit depth
	/// stack instead of recursion. Created on the stack of a <see cref="JsonValidator"/> call.
	/// </summary>
	/// <remarks>
	/// <para>Same verdicts, error codes and positions as <see cref="StructuralValidator{TUnits}"/>; the differential
	/// tests hold it to that. Stage 2 visits the tokens in input order and reports the first error the scalar
	/// validator would: the leaves (numbers, literals, strings with escapes) go through the same scalar scans
	/// (<see cref="JsonScanner{TUnits}"/>), and the error positions that aren't a structural (a depth error just after
	/// a ',' or ':', a scalar token running into another) are derived the way the scalar validator reaches them.</para>
	/// <para>Up to the first error, the input is a valid JSON prefix, and on it stage 1 and the scalar scans agree on
	/// every token boundary: a valid prefix has backslashes only inside strings, so quote parity and escapes match.
	/// After the first error nothing is read.</para>
	/// </remarks>
	internal unsafe struct TwoStageStructuralValidator<TUnits, TSource>
		where TUnits : struct, ICodeUnits
		where TSource : struct, IStructuralSource<TUnits>
	{
		private const byte ArrayFrame = 0;
		private const byte ObjectFrame = 1;

		private readonly byte* _data;
		private readonly int _length;
		private readonly JsonOperationResult* _result;
		private readonly bool _canBeEmpty;
		private readonly int _maxDepth;
		private readonly byte* _stack;

		/// <param name="stack">One byte per depth level, <paramref name="maxDepth"/> of them (the context's).</param>
		public TwoStageStructuralValidator(byte* data, int length, bool canBeEmpty, int maxDepth, byte* stack,
			JsonOperationResult* result)
		{
			_data = data;
			_length = length;
			_result = result;
			_canBeEmpty = canBeEmpty;
			_maxDepth = maxDepth;
			_stack = stack;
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
			var maxDepth = _maxDepth;
			var stack = _stack;
			var units = default(TUnits);

			var tail = stackalloc byte[JsonBlockReader<TUnits>.TailBufferBytes];
			var window = stackalloc uint[JsonStructuralStream<TUnits>.WindowEntries];
			var stream = new JsonStructuralStream<TUnits>(data, length, tail, units.ByteOrderMarkUnits(data, length));
			var source = default(TSource);
			source.Initialize(&stream, window, length);

			uint entry;
			int position;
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

			// Any value may be the root (RFC 8259); it is depth 1, so depth (open containers) starts at 0
			var depth = 0;
			var inObject = false;
			goto Value;

			// position: the '{' of the object at depth
			ObjectStart:
			position = Position(source.Next());

			if (position >= length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingObject(position, out *result);
				return;
			}

			if (units.Load(data, position) == '}')
				goto CloseContainer;

			// position: the token where a key should start
			ObjectKey:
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

			end = position;
			entry = source.Next();
			position = Position(entry);

			if (Hint.Unlikely(NeedsScalarString(entry, length)) &&
			    JsonScanner<TUnits>.SkipString(data, length, end, result) < 0)
				return;

			if (position >= length)
			{
				JsonOperationResult.ExpectedColon(position, '\0', out *result);
				return;
			}

			c = units.Load(data, position);

			if (c != ':')
			{
				JsonOperationResult.ExpectedColon(position, (char)c, out *result);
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

			// position: the first unit of a value at depth + 1 (already checked against the limit)
			Value:
			c = units.Load(data, position);

			if (c == '"')
			{
				end = position;
				entry = source.Next();
				position = Position(entry);

				if (Hint.Unlikely(NeedsScalarString(entry, length)) &&
				    JsonScanner<TUnits>.SkipString(data, length, end, result) < 0)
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
				stack[depth++] = ObjectFrame;
				inObject = true;
				goto ObjectStart;
			}

			if (c == '[')
			{
				stack[depth++] = ArrayFrame;
				inObject = false;
				goto ArrayStart;
			}

			if (c == 't' || c == 'f' || c == 'n')
			{
				end = JsonScanner<TUnits>.SkipLiteral(data, length, position, result);

				if (end < 0)
					return;

				goto AfterScalar;
			}

			JsonOperationResult.InvalidValueToken(position, (char)c, out *result);
			return;

			// end: the unit after a number or literal. A token that runs on past it (12a, truex, 1"x") has no
			// structural there, but the scalar validator stops at end and reports the unit as a bad continuation
			AfterScalar:
			position = Position(source.Next());

			// The same, with position already at the next structural
			AfterToken:
			if (end != position && end < length && JsonScanner<TUnits>.IsWhitespace(units.Load(data, end)) == false)
				position = end;

			// position: the token after a value inside the container at depth, or after the root
			AfterValue:
			if (depth == 0)
			{
				// The root is done: only whitespace may follow
				if (position < length)
					JsonOperationResult.TrailingGarbage(position, out *result);

				return;
			}

			if (inObject)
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
					goto ObjectKey;
				}

				if (c == '}')
					goto CloseContainer;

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

				goto Value;
			}

			if (c == ']')
				goto CloseContainer;

			JsonOperationResult.InvalidArrayContinuation(position, (char)c, out *result);
			return;

			// position: the '}' or ']' closing the container at depth
			CloseContainer:
			depth--;
			position = Position(source.Next());

			if (depth > 0)
				inObject = stack[depth - 1] == ObjectFrame;

			goto AfterValue;

			// position: the '[' of the array at depth
			ArrayStart:
			position = Position(source.Next());

			if (position >= length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingArray(position, out *result);
				return;
			}

			if (units.Load(data, position) == ']')
				goto CloseContainer;

			if (Hint.Unlikely(depth >= maxDepth))
			{
				JsonOperationResult.ScopeDepthLimitExceeded(position, maxDepth, out *result);
				return;
			}

			goto Value;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int Position(uint entry) => (int)(entry & JsonStructuralStream<TUnits>.PositionMask);

		// A string whose next token is flagged holds an escape; one followed by the end of input may be unterminated.
		// Both go through the scalar scan for the exact verdict
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool NeedsScalarString(uint entry, int length)
		{
			return (entry & JsonStructuralStream<TUnits>.EscapeFlag) != 0 || Position(entry) >= length;
		}
	}
}
