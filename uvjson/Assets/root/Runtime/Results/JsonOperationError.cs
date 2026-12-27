namespace Saesentsessis.Json.Schema.Results
{
	public enum JsonOperationError : ushort
	{
		// Valid JSON
		None = 0,
		
		// Stream / root scope
		EmptyStream 						= 0x0001,
		InvalidRootToken 					= 0x0002,
		TrailingGarbage 					= 0x0003,
		StreamOutOfRange 					= 0x0005,
		
		// Generic value parsing (0x0100-0x01FF range)
		UnexpectedEndWhileParsingValue		= 0x0100,
		InvalidValueToken             		= 0x0101,
		
		// Object parsing (0x0200-0x02FF range)
		UnexpectedEndWhileParsingObject		= 0x0200,
		UnexpectedEndWhileParsingKey   		= 0x0201,
		ExpectedObjectKey              		= 0x0202,
		ExpectedColon                  		= 0x0203,
		InvalidObjectContinuation      		= 0x0204,
		MissingRequiredFields				= 0x0205,
		DuplicateObjectKey					= 0x0206,
		UndeclaredObjectKey					= 0x0207,
		
		// Array parsing (0x0300-0x03FF range)
		UnexpectedEndWhileParsingArray  	= 0x0300,
		UnexpectedEndWhileParsingElement	= 0x0301,
		InvalidArrayContinuation        	= 0x0302,
		DuplicateArrayElement          		= 0x0303,

		// String parsing (0x0400-0x04FF range)
		UnexpectedEndWhileParsingString		= 0x0400,
		InvalidEscapeCharacter         		= 0x0401,
		StringIsEmpty						= 0x0402,
		InvalidUnicodeEscapeCharacter 		= 0x0403,
		UnescapedControlCharacter			= 0x0404,
		InvalidUtf8Sequence					= 0x0405,
		LoneSurrogate						= 0x0406,
		LoneSurrogateEscape					= 0x0407,
		StringLengthOutOfRange				= 0x0408,
		
		// Number parsing (0x0500-0x05FF range)
		UnexpectedEndAfterMinus				= 0x0500,
		LeadingZero            				= 0x0501,
		InvalidIntegerPart     				= 0x0502,
		MissingFractionDigits  				= 0x0503,
		MissingExponentDigits  				= 0x0504,
		InvalidExponentPart					= 0x0505,
		ExpectedWholeNumber 				= 0x0506,
		WholeNumberIsOutOfBounds			= 0x0507,
		WholeNumberIsTooSmall				= 0x0508,
		WholeNumberIsTooLarge				= 0x0509,
		DecimalNumberIsOutOfBounds			= 0x050a,
		DecimalNumberIsTooSmall				= 0x050b,
		DecimalNumberIsTooLarge				= 0x050c,
		UnsignedNumberIsTooSmall			= 0x050d,
		UnsignedNumberIsTooLarge			= 0x050e,
		
		// Literal parsing (0x0600-0x06FF range)
		InvalidLiteral						= 0x0600,
		InvalidBooleanLiteral				= 0x0601,
		InvalidNullLiteral					= 0x0602,
		
		// Schema value validation (0x0700-0x07FF range)
		ValueIsNotAnObject					= 0x0701,
		ValueIsNotAnArray					= 0x0702,
		ValueIsNotAString					= 0x0703,
		ValueIsNotANumber					= 0x0704,
		ValueIsNotABoolean					= 0x0705,
		FoundUnresolvedReference			= 0x0707,
		
		// Schema declaration validation (0x800-0x8FF range)
		UnexpectedEndWhileParsingDeclaration= 0x0800,
		InvalidDeclaration					= 0x0801,
		InvalidAnchorDeclaration			= 0x0802,
		InvalidDecimalDeclaration			= 0x0803,
		InvalidNumberDeclaration			= 0x0804,
		InvalidReferenceDeclaration			= 0x0805,
		InvalidStringDeclaration			= 0x0806,
		InvalidOptionalDeclaration			= 0x0807,
		DuplicateAnchorDeclaration			= 0x0808,
		DuplicatePropertyDeclaration		= 0x0809,
		ConflictingStringLimits				= 0x080A,
		InvalidUniqueDeclaration			= 0x080B,
		InvalidNullableDeclaration			= 0x080C,
		
		// Usage and resource limits (0x0900-0x09FF range): not a verdict about the input itself
		ScopeDepthLimitExceeded				= 0x0900,
		InvalidContext						= 0x0901,
		InvalidSchemaView					= 0x0902,
		InvalidArguments					= 0x0903,
		ScratchCapacityExceeded				= 0x0904,
		SeenCapacityExceeded				= 0x0905,
		
		// Temporary (0xFF00-0xFFFF range)
		UnsupportedOperation				= 0xff00,
	}
}