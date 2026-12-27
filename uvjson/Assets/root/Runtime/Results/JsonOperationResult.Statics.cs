using Unity.Collections;

namespace Saesentsessis.Json.Schema.Results
{
	public readonly partial struct JsonOperationResult
	{
		private static NativeHashMap<ushort, FixedString128Bytes> _errorCodeMap;

		public static readonly JsonOperationResult Succeeded = new(JsonOperationError.None, 0);

		private static void CreateErrorCodeMap()
		{
#if UNITY_6000_0_OR_NEWER
			const Allocator allocator = Allocator.Domain;
#else
			const Allocator allocator = Allocator.Persistent;
#endif

			_errorCodeMap = new NativeHashMap<ushort, FixedString128Bytes>(256, allocator)
			{
				// Stream
				{ (ushort)JsonOperationError.EmptyStream, "The input is empty. If that is fine, pass JsonValidationOptions.AllowEmpty." },
				{ (ushort)JsonOperationError.InvalidRootToken, "JSON doesn't start with '{' or '[' symbol." },
				{ (ushort)JsonOperationError.TrailingGarbage, "Unexpected text after the end of the root value." },
				{ (ushort)JsonOperationError.StreamOutOfRange, "Length of the stream falls out of range [" },
				
				// Values
				{ (ushort)JsonOperationError.UnexpectedEndWhileParsingValue, "Reached end of stream while parsing value." },
				{ (ushort)JsonOperationError.InvalidValueToken, "Error while parsing value: Found invalid symbol '" },
				
				// Objects
				{ (ushort)JsonOperationError.UnexpectedEndWhileParsingObject, "Reached end of the stream while parsing object." },
				{ (ushort)JsonOperationError.UnexpectedEndWhileParsingKey, "Reached end of stream while parsing key." },
				{ (ushort)JsonOperationError.ExpectedObjectKey, "Error while parsing object: Key is expected. Expected '\"', got '" },
				{ (ushort)JsonOperationError.ExpectedColon, "Error while parsing object: Expected ':', got '" },
				{ (ushort)JsonOperationError.InvalidObjectContinuation, "Error while parsing object: Found invalid symbol '" },
				{ (ushort)JsonOperationError.DuplicateObjectKey, "Error while validating schema: Duplicate object key." },
				{ (ushort)JsonOperationError.MissingRequiredFields, "Error while validating schema: Missing " },
				
				// Arrays
				{ (ushort)JsonOperationError.UnexpectedEndWhileParsingArray, "Reached end of stream while parsing array." },
				{ (ushort)JsonOperationError.UnexpectedEndWhileParsingElement, "Reached end of stream while parsing array element." },
				{ (ushort)JsonOperationError.InvalidArrayContinuation, "Error while parsing array: Found invalid symbol '" },
				{ (ushort)JsonOperationError.DuplicateArrayElement, "Error while validating schema: Duplicate array element." },
				
				// Strings
				{ (ushort)JsonOperationError.UnexpectedEndWhileParsingString, "Reached end of stream while parsing string." },
				{ (ushort)JsonOperationError.InvalidEscapeCharacter, "Invalid string escape character. Expected '\\\"', '\\\\', '\\/', '\\b', '\\f', '\\n', '\\r', '\\t' or '\\u', got '" },
				{ (ushort)JsonOperationError.StringIsEmpty, "Error while validating schema: String could not be empty." },
				{ (ushort)JsonOperationError.StringLengthOutOfRange, "Error while validating schema: String length is " },
				{ (ushort)JsonOperationError.InvalidUnicodeEscapeCharacter, "Invalid unicode escape character. Expected hex digit, got '" },
				{ (ushort)JsonOperationError.UnescapedControlCharacter, "Invalid string: control characters must be escaped, found U+" },
				{ (ushort)JsonOperationError.InvalidUtf8Sequence, "Invalid UTF-8 sequence starting with byte 0x" },
				{ (ushort)JsonOperationError.LoneSurrogate, "Invalid string: unpaired surrogate U+" },
				{ (ushort)JsonOperationError.LoneSurrogateEscape, "Invalid string: unpaired surrogate escape \\u" },
				
				// Numbers
				{ (ushort)JsonOperationError.UnexpectedEndAfterMinus, "Error while parsing number: Reached end of the stream after minus sign." },
				{ (ushort)JsonOperationError.LeadingZero, "Error while parsing number: Leading zeros are not allowed." },
				{ (ushort)JsonOperationError.InvalidIntegerPart, "Error while parsing number: Invalid integer part." },
				{ (ushort)JsonOperationError.MissingFractionDigits, "Error while parsing number: Missing digits after decimal point." },
				{ (ushort)JsonOperationError.MissingExponentDigits, "Error while parsing number: Missing digits in exponent." },
				{ (ushort)JsonOperationError.InvalidExponentPart, "Error while parsing number: Exponent is too large. Must be at max 3 symbols inclusive." },
				{ (ushort)JsonOperationError.ExpectedWholeNumber, "Error while parsing number: Expected a whole number, without a fraction or an exponent." },
				{ (ushort)JsonOperationError.WholeNumberIsOutOfBounds, "Error while parsing number: Whole number doesn't fit in 64 bits." },
				{ (ushort)JsonOperationError.WholeNumberIsTooSmall, "Error while parsing number: Whole number must be greater than or equal to " },
				{ (ushort)JsonOperationError.WholeNumberIsTooLarge, "Error while parsing number: Whole number must be less than or equal to " },
				{ (ushort)JsonOperationError.UnsignedNumberIsTooSmall, "Error while parsing number: Whole number must be greater than or equal to " },
				{ (ushort)JsonOperationError.UnsignedNumberIsTooLarge, "Error while parsing number: Whole number must be less than or equal to " },
				{ (ushort)JsonOperationError.DecimalNumberIsOutOfBounds, "Decimal number is too large for a 64-bit floating point value (about 1.8e308)." },
				{ (ushort)JsonOperationError.DecimalNumberIsTooSmall, "Error while parsing number: Decimal number must be greater than or equal to " },
				{ (ushort)JsonOperationError.DecimalNumberIsTooLarge, "Error while parsing number: Decimal number must be less than or equal to " },
				
				// Literals
				{ (ushort)JsonOperationError.InvalidLiteral, "Invalid literal value: Must be 'true', 'false' or 'null'." },
				{ (ushort)JsonOperationError.InvalidBooleanLiteral, "Invalid literal value: Must be 'true' or 'false'." },
				{ (ushort)JsonOperationError.InvalidNullLiteral, "Invalid literal value: Must be 'null'." },
				
				// Schema values
				{ (ushort)JsonOperationError.ValueIsNotAnObject, "Error while parsing value by schema: Expected 'Object' value." },
				{ (ushort)JsonOperationError.ValueIsNotAnArray, "Error while parsing value by schema: Expected 'Array' value." },
				{ (ushort)JsonOperationError.ValueIsNotAString, "Error while parsing value by schema: Expected 'String' value." },
				{ (ushort)JsonOperationError.ValueIsNotANumber, "Error while parsing value by schema: Expected 'Number' value." },
				{ (ushort)JsonOperationError.ValueIsNotABoolean, "Error while parsing value by schema: Expected 'Boolean' value." },
				{ (ushort)JsonOperationError.UndeclaredObjectKey, "Error while validating schema: The schema doesn't declare this key." },
				{ (ushort)JsonOperationError.FoundUnresolvedReference, "Error while parsing schema: Found unresolved reference '" },
				
				// Schema declarations
				{ (ushort)JsonOperationError.UnexpectedEndWhileParsingDeclaration, "Reached end of stream while parsing schema declaration." },
				{ (ushort)JsonOperationError.InvalidDeclaration, "Error while parsing schema: Invalid declaration token." },
				{ (ushort)JsonOperationError.InvalidAnchorDeclaration, "Error while parsing schema: Invalid anchor declaration." },
				{ (ushort)JsonOperationError.InvalidDecimalDeclaration, "Error while parsing schema: Invalid decimal declaration." },
				{ (ushort)JsonOperationError.InvalidNumberDeclaration, "Error while parsing schema: Invalid number declaration." },
				{ (ushort)JsonOperationError.InvalidReferenceDeclaration, "Error while parsing schema: Invalid reference declaration." },
				{ (ushort)JsonOperationError.InvalidStringDeclaration, "Error while parsing schema: Invalid string declaration." },
				{ (ushort)JsonOperationError.InvalidOptionalDeclaration, "Error while parsing schema: Invalid optional declaration." },
				{ (ushort)JsonOperationError.DuplicateAnchorDeclaration, "Error while parsing schema: Duplicate anchor declaration '" },
				{ (ushort)JsonOperationError.DuplicatePropertyDeclaration, "Error while parsing schema: This object already declares the key." },
				{ (ushort)JsonOperationError.ConflictingStringLimits, "Error while parsing schema: String 'min' must be from 1 to 'max', and can't be combined with 'empty: true'." },
				{ (ushort)JsonOperationError.InvalidUniqueDeclaration, "Error while parsing schema: '#unique' compares numbers, strings or bools, '#unique(key)' a number or string of objects." },
				{ (ushort)JsonOperationError.InvalidNullableDeclaration, "Error while parsing schema: '#nullable' goes before a type that can't be null yet, and '#null' isn't a type." },
				
				// Usage and resource limits
				{ (ushort)JsonOperationError.ScopeDepthLimitExceeded, "Reached scope recursion limit of " },
				{ (ushort)JsonOperationError.InvalidContext, "Validation context is not created." },
				{ (ushort)JsonOperationError.InvalidSchemaView, "Schema view is empty or its root index is out of range." },
				{ (ushort)JsonOperationError.ScratchCapacityExceeded, "Validation context scratch is too small (create it with ForSchema); words needed: " },
				{ (ushort)JsonOperationError.SeenCapacityExceeded, "Too many undeclared keys or unique elements for the context (see its seenCapacity); it has room for " },
				{ (ushort)JsonOperationError.InvalidArguments, "Invalid arguments: negative length, null data with a positive length, or options that exclude each other." },
				
				// Temporary
				{ (ushort)JsonOperationError.UnsupportedOperation, "Unsupported JSON operation." }
			};
			
#if UNITY_EDITOR
			UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += DisposeErrorCodeMap;
			UnityEditor.EditorApplication.quitting += DisposeErrorCodeMap;
#endif
		}

#if UNITY_EDITOR
		private static void DisposeErrorCodeMap()
		{
			UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= DisposeErrorCodeMap;
			UnityEditor.EditorApplication.quitting -= DisposeErrorCodeMap;

			_errorCodeMap.Dispose();
		}
#endif
	}
}
