using Unity.Collections;

namespace Saesentsessis.Json.Schema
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
				{ (ushort)JsonOperationError.EmptyStream, "Stream is empty. If this is the desired input - leave 'allowEmpty' unchecked." },
				{ (ushort)JsonOperationError.InvalidRootToken, "JSON doesn't start with '{' or '[' symbol." },
				{ (ushort)JsonOperationError.TrailingGarbage, "Provided stream is corrupted." },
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
				{ (ushort)JsonOperationError.MissingRequiredFields, "Error while validating schema: Missing required fields." },
				
				// Arrays
				{ (ushort)JsonOperationError.UnexpectedEndWhileParsingArray, "Reached end of stream while parsing array." },
				{ (ushort)JsonOperationError.UnexpectedEndWhileParsingElement, "Reached end of stream while parsing array element." },
				{ (ushort)JsonOperationError.InvalidArrayContinuation, "Error while parsing array: Found invalid symbol '" },
				{ (ushort)JsonOperationError.DuplicateArrayElement, "Error while parsing array: Duplicate array element found at index " },
				
				// Strings
				{ (ushort)JsonOperationError.UnexpectedEndWhileParsingString, "Reached end of stream while parsing string." },
				{ (ushort)JsonOperationError.InvalidEscapeCharacter, "Invalid string escape character. Expected '\\\"', '\\\\', '\\/', '\\b', '\\f', '\\n', '\\r', '\\t' or '\\u', got '" },
				{ (ushort)JsonOperationError.StringIsEmpty, "Error while validating schema: String could not be empty." },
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
				{ (ushort)JsonOperationError.ExpectedWholeNumber, "Error while parsing number: Expected whole number, got decimal." },
				{ (ushort)JsonOperationError.WholeNumberIsOutOfBounds, "Whole number length is out of bounds. Max length is 19 symbols." },
				{ (ushort)JsonOperationError.WholeNumberIsTooSmall, "Error while parsing number: Whole number must be greater than or equal to " },
				{ (ushort)JsonOperationError.WholeNumberIsTooLarge, "Error while parsing number: Whole number must be less than or equal to " },
				{ (ushort)JsonOperationError.DecimalNumberIsOutOfBounds, "Decimal number length is out of bounds. Max length is 308 symbols." },
				{ (ushort)JsonOperationError.DecimalNumberIsTooSmall, "Error while parsing number: Decimal number must be greater than or equal to " },
				{ (ushort)JsonOperationError.DecimalNumberIsTooLarge, "Error while parsing number: Decimal number must be less than or equal to " },
				
				// Literals
				{ (ushort)JsonOperationError.InvalidLiteral, "Invalid literal value: Must be 'true', 'false' or 'null'." },
				{ (ushort)JsonOperationError.InvalidBooleanLiteral, "Invalid literal value: Must be 'true' or 'false'." },
				{ (ushort)JsonOperationError.InvalidNullLiteral, "Invalid literal value: Must be 'null'." },
				
				// Schema values
				{ (ushort)JsonOperationError.ValueIsNotANull, "Error while parsing value by schema: Expected 'Null' value." },
				{ (ushort)JsonOperationError.ValueIsNotAnObject, "Error while parsing value by schema: Expected 'Object' value." },
				{ (ushort)JsonOperationError.ValueIsNotAnArray, "Error while parsing value by schema: Expected 'Array' value." },
				{ (ushort)JsonOperationError.ValueIsNotAString, "Error while parsing value by schema: Expected 'String' value." },
				{ (ushort)JsonOperationError.ValueIsNotANumber, "Error while parsing value by schema: Expected 'Number' value." },
				{ (ushort)JsonOperationError.ValueIsNotABoolean, "Error while parsing value by schema: Expected 'Boolean' value." },
				{ (ushort)JsonOperationError.InvalidObjectSchema, "Error while parsing schema: Invalid object schema declaration." },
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
				
				// Usage and resource limits
				{ (ushort)JsonOperationError.ScopeDepthLimitExceeded, "Reached scope recursion limit of " },
				{ (ushort)JsonOperationError.InvalidContext, "Validation context is not created." },
				{ (ushort)JsonOperationError.InvalidSchemaView, "Schema view is empty or its root index is out of range." },
				{ (ushort)JsonOperationError.ScratchCapacityExceeded, "Validation context scratch is too small (create it with ForSchema); words needed: " },
				{ (ushort)JsonOperationError.InvalidArguments, "Invalid arguments: negative length, or null data with a positive length." },
				
				// Temporary
				{ (ushort)JsonOperationError.UnsupportedOperation, "Unsupported JSON operation." }
			};
			
#if UNITY_EDITOR
			UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= AssemblyReloadEventsOnBeforeAssemblyReload;
			UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += AssemblyReloadEventsOnBeforeAssemblyReload;
#endif
		}

#if UNITY_EDITOR
		private static void AssemblyReloadEventsOnBeforeAssemblyReload()
		{
			UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= AssemblyReloadEventsOnBeforeAssemblyReload;
			
			_errorCodeMap.Dispose();
		}
#endif
	}
}