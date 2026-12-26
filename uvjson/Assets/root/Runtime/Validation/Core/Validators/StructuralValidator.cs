using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation.Core.Characters;

namespace Saesentsessis.Json.Schema.Validation.Core.Validators
{
	/// <summary>
	/// Structural JSON validation, generic over the input encoding. Created on the stack of a
	/// <see cref="JsonValidator"/> call.
	/// </summary>
	/// <remarks>
	/// The single-pass structural validator: <see cref="JsonValidator"/> runs it on inputs shorter than
	/// <see cref="JsonValidator.TwoStageMinimumLength"/>, and it is the reference the two-stage validator
	/// (<see cref="TwoStageStructuralValidator{TUnits,TSource}"/>) is held to.
	/// </remarks>
	internal unsafe struct StructuralValidator<TUnits> where TUnits : struct, ICodeUnits
	{
		private readonly byte* _data;
		private readonly int _length;
		private readonly JsonOperationResult* _result;
		private readonly bool _canBeEmpty;
		private readonly int _maxDepth;

		private int _depth;
		private int _index;

		public StructuralValidator(byte* data, int length, bool canBeEmpty, int maxDepth, JsonOperationResult* result)
		{
			_data = data;
			_length = length;
			_result = result;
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
			_index = JsonScanner<TUnits>.SkipWhitespaces(_data, _length, default(TUnits).ByteOrderMarkUnits(_data, _length));

			if ((uint)_index >= (uint)_length)
			{
				// Empty or whitespace-only input
				if (_canBeEmpty == false)
					JsonOperationResult.EmptyStream(_index, out *_result);

				return;
			}

			// Any value may be the root (RFC 8259); it is depth 1, as in the schema validator
			if (ParseValue() == false)
				return;

			_index = JsonScanner<TUnits>.SkipWhitespaces(_data, _length, _index);

			if (_index == _length)
				return;

			JsonOperationResult.TrailingGarbage(_index, out *_result);
		}

		private bool ParseValue()
		{
			_depth++;

			if (_depth > _maxDepth)
			{
				JsonOperationResult.ScopeDepthLimitExceeded(_index, _maxDepth, out *_result);
				_depth--;
				return false;
			}

			SkipWhitespaces();

			if ((uint)_index >= (uint)_length)
			{
				JsonOperationResult.UnexpectedEndWhileParsingValue(_index, out *_result);
				return false;
			}

			var result = Load(_index) switch
			{
				'{' => ParseObject(),
				'[' => ParseArray(),
				'"' => SkipString(),
				't' or 'f' or 'n' => SkipLiteral(),
				'-' or (>= '0' and <= '9') => SkipNumber(),
				_ => ReturnInvalid()
			};

			_depth--;

			return result;
		}

		private bool ParseObject()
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

				if ((uint)_index >= (uint)_length)
				{
					JsonOperationResult.ExpectedColon(_index, '\0', out *_result);
					return false;
				}

				if (Load(_index) != ':')
				{
					JsonOperationResult.ExpectedColon(_index, (char)Load(_index), out *_result);
					return false;
				}

				_index++;

				// Value
				if (ParseValue() == false)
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

		private bool ParseArray()
		{
			// Skip '['
			_index++;
			SkipWhitespaces();

			if ((uint)_index >= (uint)_length)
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

			while (true)
			{
				if (ParseValue() == false)
					return false;

				SkipWhitespaces();

				if ((uint)_index >= (uint)_length)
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

		private bool SkipString()
		{
			var index = JsonScanner<TUnits>.SkipString(_data, _length, _index, _result);

			if (index < 0)
				return false;

			_index = index;
			return true;
		}

		private bool SkipNumber()
		{
			var index = JsonScanner<TUnits>.SkipNumber(_data, _length, _index, _result);

			if (index < 0)
				return false;

			_index = index;
			return true;
		}

		private bool SkipLiteral()
		{
			var index = JsonScanner<TUnits>.SkipLiteral(_data, _length, _index, _result);

			if (index < 0)
				return false;

			_index = index;
			return true;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void SkipWhitespaces()
		{
			_index = JsonScanner<TUnits>.SkipWhitespaces(_data, _length, _index);
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private bool ReturnInvalid()
		{
			JsonOperationResult.InvalidValueToken(_index, (char)Load(_index), out *_result);
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private int Load(int index) => default(TUnits).Load(_data, index);
	}
}
