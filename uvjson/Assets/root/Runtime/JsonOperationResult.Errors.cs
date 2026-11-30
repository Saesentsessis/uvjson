using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema
{
	public readonly partial struct JsonOperationResult
	{
		#region Stream/Root

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void EmptyStream(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.EmptyStream, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidRootToken(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidRootToken, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void TrailingGarbage(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.TrailingGarbage, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void StreamOutOfRange(int indexAt, int min, int max, out JsonOperationResult result)
		{
			var metadata = ((ulong)min << 32) | (uint)max;
			
			result = new JsonOperationResult(JsonOperationError.StreamOutOfRange, indexAt, 0, metadata);
		}

		#endregion

		#region Value Parsing

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void UnexpectedEndWhileParsingValue(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.UnexpectedEndWhileParsingValue, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidValueToken(int indexAt, char actual, out JsonOperationResult result)
		{
			ulong metadata = actual;
			result = new JsonOperationResult(JsonOperationError.InvalidValueToken, indexAt, 0, metadata);
		}
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static unsafe void ScopeDepthLimitExceeded(int indexAt, int limit, out JsonOperationResult result)
		{
			ulong metadata = 0;
			*(int*)&metadata = limit;
			result = new JsonOperationResult(JsonOperationError.ScopeDepthLimitExceeded, indexAt, 0, metadata);
		}

		#endregion

		#region Object Parsing

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void UnexpectedEndWhileParsingObject(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.UnexpectedEndWhileParsingObject, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void UnexpectedEndWhileParsingKey(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.UnexpectedEndWhileParsingKey, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void ExpectedObjectKey(int indexAt, char actual, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.ExpectedObjectKey, indexAt, 0, actual);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void ExpectedColon(int indexAt, char actual, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.ExpectedColon, indexAt, 0, actual);
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidObjectContinuation(int indexAt, char actual, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidObjectContinuation, indexAt, 0, actual);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void MissingRequiredFields(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.MissingRequiredFields, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void DuplicateObjectKey(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.DuplicateObjectKey, indexAt);
		
		#endregion

		#region Array Parsing

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void UnexpectedEndWhileParsingArray(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.UnexpectedEndWhileParsingArray, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void UnexpectedEndWhileParsingElement(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.UnexpectedEndWhileParsingElement, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static unsafe void InvalidArrayContinuation(int indexAt, char actual, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidArrayContinuation, indexAt, 0, actual);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static unsafe void DuplicateArrayElement(int indexAt, int duplicateIndexAt, out JsonOperationResult result)
		{
			ulong metadata = 0;
			*(int*)&metadata = duplicateIndexAt;
			result = new JsonOperationResult(JsonOperationError.DuplicateArrayElement, indexAt, 0, metadata);
		}
		
		#endregion

		#region String Parsing

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void UnexpectedEndWhileParsingString(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.UnexpectedEndWhileParsingString, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidEscapeCharacter(int indexAt, char actual, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidEscapeCharacter, indexAt, 0, actual);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void StringIsEmpty(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.StringIsEmpty, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidUnicodeEscapeCharacter(int indexAt, char actual, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidUnicodeEscapeCharacter, indexAt, 0, actual);

		/// <summary>A raw unit below U+0020 inside a string; <paramref name="unit"/> is its value.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void UnescapedControlCharacter(int indexAt, int unit, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.UnescapedControlCharacter, indexAt, 0, (ulong)unit);

		/// <summary>An ill-formed UTF-8 sequence; <paramref name="leadByte"/> is the byte at <paramref name="indexAt"/>.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidUtf8Sequence(int indexAt, int leadByte, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidUtf8Sequence, indexAt, 0, (ulong)leadByte);

		/// <summary>An unpaired raw UTF-16 surrogate; <paramref name="unit"/> is its value.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void LoneSurrogate(int indexAt, int unit, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.LoneSurrogate, indexAt, 0, (ulong)unit);

		/// <summary>
		/// An unpaired surrogate escape; <paramref name="indexAt"/> is its backslash, <paramref name="code"/> its value.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void LoneSurrogateEscape(int indexAt, int code, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.LoneSurrogateEscape, indexAt, 0, (ulong)code);
		
		#endregion

		#region Number Parsing

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void UnexpectedEndAfterMinus(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.UnexpectedEndAfterMinus, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void LeadingZero(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.LeadingZero, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidIntegerPart(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.InvalidIntegerPart, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void MissingFractionDigits(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.MissingFractionDigits, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void MissingExponentDigits(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.MissingExponentDigits, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidExponentPart(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidExponentPart, indexAt);
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void ExpectedWholeNumber(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.ExpectedWholeNumber, indexAt);

		public static void WholeNumberOverflow(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.WholeNumberIsOutOfBounds, indexAt);

		public static void WholeNumberIsTooSmall(int indexAt, long min, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.WholeNumberIsTooSmall, indexAt, 0, math.asulong(min));

		public static void WholeNumberIsTooLarge(int indexAt, long max, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.WholeNumberIsTooLarge, indexAt, 0, math.asulong(max));
		
		public static void DecimalNumberOverflow(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.DecimalNumberIsOutOfBounds, indexAt);

		public static void DecimalNumberIsTooSmall(int indexAt, double min, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.DecimalNumberIsTooSmall, indexAt, 0, math.asulong(min));
		
		public static void DecimalNumberIsTooLarge(int indexAt, double max, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.DecimalNumberIsTooLarge, indexAt, 0, math.asulong(max));
		
		#endregion

		#region Literal Parsing
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidLiteral(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.InvalidLiteral, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidBooleanLiteral(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.InvalidBooleanLiteral, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidNullLiteral(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.InvalidNullLiteral, indexAt);

		#endregion

		#region Schema Value
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void ValueIsNotANull(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.ValueIsNotANull, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void ValueIsNotAnObject(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.ValueIsNotAnObject, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void ValueIsNotAnArray(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.ValueIsNotAnArray, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void ValueIsNotAString(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.ValueIsNotAString, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void ValueIsNotANumber(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.ValueIsNotANumber, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void ValueIsNotABoolean(int indexAt, out JsonOperationResult result) 
			=> result = new JsonOperationResult(JsonOperationError.ValueIsNotABoolean, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidObjectSchema(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidObjectSchema, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static unsafe void FoundUnresolvedReference(int indexAt, int length, out JsonOperationResult result)
		{
			ulong metadata = 0;
			*(int*)&metadata = length;
			result = new JsonOperationResult(JsonOperationError.FoundUnresolvedReference, indexAt, 0, metadata);
		}

		#endregion

		#region Schema Declarations

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void UnexpectedEndWhileParsingDeclaration(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.UnexpectedEndWhileParsingDeclaration, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidDeclaration(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidDeclaration, indexAt);
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidAnchorDeclaration(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidAnchorDeclaration, indexAt);
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidNumberDeclaration(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidNumberDeclaration, indexAt);
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidDecimalDeclaration(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidDecimalDeclaration, indexAt);
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidReferenceDeclaration(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidReferenceDeclaration, indexAt);
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidStringDeclaration(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidStringDeclaration, indexAt);
		
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidOptionalDeclaration(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidOptionalDeclaration, indexAt);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static unsafe void DuplicateAnchorDeclaration(int indexAt, int length, out JsonOperationResult result)
		{
			ulong metadata = 0;
			*(int*)&metadata = length;
			result = new JsonOperationResult(JsonOperationError.DuplicateAnchorDeclaration, indexAt, 0, metadata);
		}

		#endregion

		#region Usage and resource limits

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidContext(out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidContext, 0);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidSchemaView(out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidSchemaView, 0);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void InvalidArguments(out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.InvalidArguments, 0);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void ScratchCapacityExceeded(int indexAt, int wordsNeeded, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.ScratchCapacityExceeded, indexAt, 0, (ulong)wordsNeeded);

		#endregion

		#region Temporary

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void UnsupportedOperation(int indexAt, out JsonOperationResult result)
			=> result = new JsonOperationResult(JsonOperationError.UnsupportedOperation, indexAt);

		#endregion
	}
}