using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Results
{
	public readonly partial struct JsonOperationResult
	{
		#region Stream/Root

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void EmptyStream(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.EmptyStream, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidRootToken(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidRootToken, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void TrailingGarbage(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.TrailingGarbage, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void StreamOutOfRange(int indexAt, int min, int max, out JsonOperationResult result)
		{
			var metadata = ((ulong)min << 32) | (uint)max;
			
			result = new JsonOperationResult(JsonOperationError.StreamOutOfRange, indexAt, 0, metadata);
		}

		#endregion

		#region Value Parsing

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void UnexpectedEndWhileParsingValue(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.UnexpectedEndWhileParsingValue, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidValueToken(int indexAt, char actual, out JsonOperationResult result)
		{
			ulong metadata = actual;
			result = new JsonOperationResult(JsonOperationError.InvalidValueToken, indexAt, 0, metadata);
		}
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static unsafe void ScopeDepthLimitExceeded(int indexAt, int limit, out JsonOperationResult result)
		{
			ulong metadata = 0;
			*(int*)&metadata = limit;
			result = new JsonOperationResult(JsonOperationError.ScopeDepthLimitExceeded, indexAt, 0, metadata);
		}

		#endregion

		#region Object Parsing

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void UnexpectedEndWhileParsingObject(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.UnexpectedEndWhileParsingObject, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void UnexpectedEndWhileParsingKey(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.UnexpectedEndWhileParsingKey, indexAt);

		/// <summary><see cref="UnexpectedEndWhileParsingKey"/> of a key that has started, at <paramref name="keyStart"/>.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void UnexpectedEndInsideKey(int indexAt, int keyStart, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.UnexpectedEndWhileParsingKey, indexAt, 0,
				(ulong)(uint)(indexAt - keyStart) << 32);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void ExpectedObjectKey(int indexAt, char actual, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.ExpectedObjectKey, indexAt, 0, actual);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void ExpectedColon(int indexAt, char actual, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.ExpectedColon, indexAt, 0, actual);
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidObjectContinuation(int indexAt, char actual, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidObjectContinuation, indexAt, 0, actual);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void MissingRequiredFields(int indexAt, int firstProperty, int count, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.MissingRequiredFields, indexAt, 0,
				(ulong)(uint)count << 32 | (uint)firstProperty);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void DuplicateObjectKey(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.DuplicateObjectKey, indexAt);
		
		#endregion

		#region Array Parsing

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void UnexpectedEndWhileParsingArray(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.UnexpectedEndWhileParsingArray, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void UnexpectedEndWhileParsingElement(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.UnexpectedEndWhileParsingElement, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static unsafe void InvalidArrayContinuation(int indexAt, char actual, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidArrayContinuation, indexAt, 0, actual);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void DuplicateArrayElement(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.DuplicateArrayElement, indexAt);
		
		#endregion

		#region String Parsing

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void UnexpectedEndWhileParsingString(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.UnexpectedEndWhileParsingString, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidEscapeCharacter(int indexAt, char actual, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidEscapeCharacter, indexAt, 0, actual);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void StringIsEmpty(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.StringIsEmpty, indexAt);

		/// <param name="indexAt">The string's opening quote.</param>
		/// <param name="length">As counted by the <see cref="JsonValidationOptions"/>; the metadata's high 32 bits.</param>
		/// <param name="limit">The limit it breaks, the minimum if above the length and the maximum if below; the
		/// metadata's low 32 bits.</param>
		internal static void StringLengthOutOfRange(int indexAt, int length, uint limit, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.StringLengthOutOfRange, indexAt, 0,
				((ulong)(uint)length << 32) | limit);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidUnicodeEscapeCharacter(int indexAt, char actual, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidUnicodeEscapeCharacter, indexAt, 0, actual);

		/// <summary>A raw unit below U+0020 inside a string; <paramref name="unit"/> is its value.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void UnescapedControlCharacter(int indexAt, int unit, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.UnescapedControlCharacter, indexAt, 0, (ulong)unit);

		/// <summary>An ill-formed UTF-8 sequence; <paramref name="leadByte"/> is the byte at <paramref name="indexAt"/>.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidUtf8Sequence(int indexAt, int leadByte, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidUtf8Sequence, indexAt, 0, (ulong)leadByte);

		/// <summary>An unpaired raw UTF-16 surrogate; <paramref name="unit"/> is its value.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void LoneSurrogate(int indexAt, int unit, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.LoneSurrogate, indexAt, 0, (ulong)unit);

		/// <summary>
		/// An unpaired surrogate escape; <paramref name="indexAt"/> is its backslash, <paramref name="code"/> its value.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void LoneSurrogateEscape(int indexAt, int code, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.LoneSurrogateEscape, indexAt, 0, (ulong)code);
		
		#endregion

		#region Number Parsing

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void UnexpectedEndAfterMinus(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.UnexpectedEndAfterMinus, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void LeadingZero(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.LeadingZero, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidIntegerPart(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.InvalidIntegerPart, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void MissingFractionDigits(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.MissingFractionDigits, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void MissingExponentDigits(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.MissingExponentDigits, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidExponentPart(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidExponentPart, indexAt);
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void ExpectedWholeNumber(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.ExpectedWholeNumber, indexAt);

		internal static void WholeNumberOverflow(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.WholeNumberIsOutOfBounds, indexAt);

		internal static void WholeNumberIsTooSmall(int indexAt, long min, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.WholeNumberIsTooSmall, indexAt, 0, math.asulong(min));

		internal static void WholeNumberIsTooLarge(int indexAt, long max, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.WholeNumberIsTooLarge, indexAt, 0, math.asulong(max));
		
		internal static void UnsignedNumberIsTooSmall(int indexAt, ulong min, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.UnsignedNumberIsTooSmall, indexAt, 0, min);

		internal static void UnsignedNumberIsTooLarge(int indexAt, ulong max, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.UnsignedNumberIsTooLarge, indexAt, 0, max);

		internal static void DecimalNumberOverflow(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.DecimalNumberIsOutOfBounds, indexAt);

		internal static void DecimalNumberIsTooSmall(int indexAt, double min, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.DecimalNumberIsTooSmall, indexAt, 0, math.asulong(min));
		
		internal static void DecimalNumberIsTooLarge(int indexAt, double max, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.DecimalNumberIsTooLarge, indexAt, 0, math.asulong(max));
		
		#endregion

		#region Literal Parsing
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidLiteral(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.InvalidLiteral, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidBooleanLiteral(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.InvalidBooleanLiteral, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidNullLiteral(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.InvalidNullLiteral, indexAt);

		#endregion

		#region Schema Value
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void ValueIsNotAnObject(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.ValueIsNotAnObject, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void ValueIsNotAnArray(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.ValueIsNotAnArray, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void ValueIsNotAString(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.ValueIsNotAString, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void ValueIsNotANumber(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.ValueIsNotANumber, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void ValueIsNotABoolean(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.ValueIsNotABoolean, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void UndeclaredObjectKey(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.UndeclaredObjectKey, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static unsafe void FoundUnresolvedReference(int indexAt, int length, out JsonOperationResult result)
		{
			ulong metadata = 0;
			*(int*)&metadata = length;
			result = new JsonOperationResult(JsonOperationError.FoundUnresolvedReference, indexAt, 0, metadata);
		}

		#endregion

		#region Schema Declarations

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void UnexpectedEndWhileParsingDeclaration(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.UnexpectedEndWhileParsingDeclaration, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidDeclaration(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidDeclaration, indexAt);
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidAnchorDeclaration(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidAnchorDeclaration, indexAt);
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidNumberDeclaration(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidNumberDeclaration, indexAt);
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidDecimalDeclaration(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidDecimalDeclaration, indexAt);
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidReferenceDeclaration(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidReferenceDeclaration, indexAt);
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidStringDeclaration(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidStringDeclaration, indexAt);
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidOptionalDeclaration(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidOptionalDeclaration, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static unsafe void DuplicateAnchorDeclaration(int indexAt, int length, out JsonOperationResult result)
		{
			ulong metadata = 0;
			*(int*)&metadata = length;
			result = new JsonOperationResult(JsonOperationError.DuplicateAnchorDeclaration, indexAt, 0, metadata);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void DuplicatePropertyDeclaration(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.DuplicatePropertyDeclaration, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidUniqueDeclaration(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidUniqueDeclaration, indexAt);

		internal static void InvalidNullableDeclaration(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidNullableDeclaration, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void ConflictingStringLimits(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.ConflictingStringLimits, indexAt);

		#endregion

		#region Usage and resource limits

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidContext(out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidContext, 0);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidSchemaView(out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidSchemaView, 0);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void InvalidArguments(out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidArguments, 0);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void ScratchCapacityExceeded(int indexAt, int wordsNeeded, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.ScratchCapacityExceeded, indexAt, 0, (ulong)wordsNeeded);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void SeenCapacityExceeded(int indexAt, int capacity, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.SeenCapacityExceeded, indexAt, 0, (ulong)capacity);

		#endregion

		#region Temporary

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void UnsupportedOperation(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.UnsupportedOperation, indexAt);

		#endregion
	}
}