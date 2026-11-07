using System.Runtime.CompilerServices;
using Unity.Mathematics;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Utils
{
	public static unsafe class Int64Parser
	{
		// 9 999 999 999 999 999 999 < 2^64, so it still fits a ulong accumulator
		public const int MaxDigits = 19;
		
		// SWAR digit detection
		private const ulong AsciiZeros = 
	}
	
	public static unsafe class NumberParsingUtils
	{
		#region Whole Numbers
		
		/// <summary>
		/// Unmanaged, zero allocation way to parse whole number.
		/// </summary>
		/// <param name="utf8StringPtr">Data buffer pointer.</param>
		/// <param name="length">Length of the data buffer.</param>
		/// <param name="index">Index where the number starts.</param>
		/// <param name="result">Error container.</param>
		/// <param name="range">Byte range, where the number lies.</param>
		/// <returns>True, if number was parsed successfully. False otherwise.</returns>
		public static bool ParseWholeNumber(
			byte* utf8StringPtr, int length, ref int index, ref JsonOperationResult result, out RangeInt range)
		{
			var startIndex = index;
			var c = utf8StringPtr[startIndex];

			if (c == (byte)'0')
			{
				index++;
				if (index < length && ParsingUtils.IsAsciiDigit(utf8StringPtr[index]))
				{
					JsonOperationResult.LeadingZero(index, out result);
					range = default;
					return false;
				}
			}
			else if (c is >= (byte)'1' and <= (byte)'9')
			{
				index++;
				while (index < length && ParsingUtils.IsAsciiDigit(utf8StringPtr[index]))
					index++;
			}
			else
			{
				JsonOperationResult.InvalidIntegerPart(index, out result);
				range = default;
				return false;
			}

			if (index < length && utf8StringPtr[index] is (byte)'.' or (byte)'e' or (byte)'E')
			{
				JsonOperationResult.ExpectedWholeNumber(index, out result);
				range = default;
				return false;
			}

			range = new RangeInt(startIndex, index - startIndex);
			return true;
		}
		
		/// <summary>
		/// Unmanaged, zero allocation way to parse whole number.
		/// </summary>
		/// <param name="utf16StringPtr">Data buffer pointer.</param>
		/// <param name="length">Length of the data buffer.</param>
		/// <param name="index">Index where the number starts.</param>
		/// <param name="result">Error container.</param>
		/// <param name="range">Char range, where the number lies.</param>
		/// <returns>True, if number was parsed successfully. False otherwise.</returns>
		public static bool ParseWholeNumber(
			char* utf16StringPtr, int length, ref int index, ref JsonOperationResult result, out RangeInt range)
		{
			var startIndex = index;
			var c = utf16StringPtr[startIndex];

			if (c == '0')
			{
				index++;
				if (index < length && ParsingUtils.IsAsciiDigit(utf16StringPtr[index]))
				{
					JsonOperationResult.LeadingZero(index, out result);
					range = default;
					return false;
				}
			}
			else if (c is >= '1' and <= '9')
			{
				index++;
				while (index < length && ParsingUtils.IsAsciiDigit(utf16StringPtr[index]))
					index++;
			}
			else
			{
				JsonOperationResult.InvalidIntegerPart(index, out result);
				range = default;
				return false;
			}

			if (index < length && utf16StringPtr[index] is '.' or 'e' or 'E')
			{
				JsonOperationResult.ExpectedWholeNumber(index, out result);
				range = default;
				return false;
			}

			range = new RangeInt(startIndex, index - startIndex);
			return true;
		}

		/// <summary>
		/// Converts from a byte pointer to a long within the specified range.
		/// </summary>
		/// <param name="utf8StringPtr">Data buffer pointer.</param>
		/// <param name="range">Range, within which a number is declared.</param>
		/// <returns>Parsed long value.</returns>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static long ParseInt64(byte* utf8StringPtr, RangeInt range)
		{
			long accumulator = 0;
			var end = range.start + range.length;
			
			for (var i = range.start; i < end; i++)
				accumulator = accumulator * 10 + (utf8StringPtr[i] - '0');

			return accumulator;
		}

		/// <summary>
		/// Converts from a char pointer to a long within the specified range.
		/// </summary>
		/// <param name="utf16StringPtr">Data buffer pointer.</param>
		/// <param name="range">Range, within which a number is declared.</param>
		/// <returns>Parsed long value.</returns>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static long ParseInt64(char* utf16StringPtr, RangeInt range)
		{
			long accumulator = 0;
			var end = range.start + range.length;
			
			for (var i = range.start; i < end; i++)
			{
				accumulator = accumulator * 10 + (utf16StringPtr[i] - '0');
			}

			return accumulator;
		}

		#endregion

		#region Decimal Numbers
		
		/// <summary>
		/// Unmanaged, zero allocation way to parse decimal number.
		/// </summary>
		/// <param name="utf8StringPtr">Data buffer pointer.</param>
		/// <param name="length">Length of the data buffer.</param>
		/// <param name="index">Index where the number starts.</param>
		/// <param name="result">Error container.</param>
		/// <param name="integerRange">Byte range, where the whole part lies.</param>
		/// <param name="fractionRange">Byte range, where the fraction part lies.</param>
		/// <param name="exponentRange">Byte range, where the exponent part lies.</param>
		/// <returns>True, if number was parsed successfully. False otherwise.</returns>
		public static bool ParseDecimalNumber(
			byte* utf8StringPtr, int length, ref int index, ref JsonOperationResult result, 
			out RangeInt integerRange, out RangeInt fractionRange, out RangeInt exponentRange)
	    {
	        integerRange = default;
	        fractionRange = default;
	        exponentRange = default;
	        
	        var startIndex = index;
	        var c = utf8StringPtr[startIndex];

	        // Integer Part
	        if (c == (byte)'0')
	        {
	            index++;
	            if (index < length && ParsingUtils.IsAsciiDigit(utf8StringPtr[index]))
	            {
	                JsonOperationResult.LeadingZero(index, out result);
	                return false;
	            }
	        }
	        else if (c is >= (byte)'1' and <= (byte)'9')
	        {
	            index++;
	            while (index < length && ParsingUtils.IsAsciiDigit(utf8StringPtr[index]))
	                index++;
	        }
	        else
	        {
	            JsonOperationResult.InvalidIntegerPart(index, out result);
	            return false;
	        }
	        
	        integerRange = new RangeInt(startIndex, index - startIndex);

	        // Fractional Part
	        if (index < length && utf8StringPtr[index] == (byte)'.')
	        {
	            index++; // Skip dot
	            startIndex = index;

	            if (index >= length || !ParsingUtils.IsAsciiDigit(utf8StringPtr[index]))
	            {
	                JsonOperationResult.MissingFractionDigits(index, out result);
	                return false;
	            }
	            
	            while (index < length && ParsingUtils.IsAsciiDigit(utf8StringPtr[index]))
	                index++;
	            
	            fractionRange = new RangeInt(startIndex, index - startIndex);
	        }

	        // Exponent Part
	        if (index < length && utf8StringPtr[index] is (byte)'e' or (byte)'E')
	        {
	            index++; // Skip exponent symbol

	            if (index >= length)
	            {
	                JsonOperationResult.MissingExponentDigits(index, out result);
	                return false;
	            }

	            // Account for both optional '+' and '-' in JSON exponent
	            if (utf8StringPtr[index] is (byte)'-' or (byte)'+')
	                index++;

	            startIndex = index; // Start range specifically at the digits

	            if (index >= length || !ParsingUtils.IsAsciiDigit(utf8StringPtr[index]))
	            {
	                JsonOperationResult.InvalidExponentPart(index, out result);
	                return false;
	            }

	            while (index < length && ParsingUtils.IsAsciiDigit(utf8StringPtr[index]))
	                index++;
	            
	            exponentRange = new RangeInt(startIndex, index - startIndex);
	        }
	        
	        return true;
	    }
		
		/// <summary>
		/// Unmanaged, zero allocation way to parse decimal number.
		/// </summary>
		/// <param name="utf16StringPtr">Data buffer pointer.</param>
		/// <param name="length">Length of the data buffer.</param>
		/// <param name="index">Index where the number starts.</param>
		/// <param name="result">Error container.</param>
		/// <param name="integerRange">Char range, where the whole part lies.</param>
		/// <param name="fractionRange">Char range, where the fraction part lies.</param>
		/// <param name="exponentRange">Char range, where the exponent part lies.</param>
		/// <returns>True, if number was parsed successfully. False otherwise.</returns>
		public static bool ParseDecimalNumber(
			char* utf16StringPtr, int length, ref int index, ref JsonOperationResult result, 
			out RangeInt integerRange, out RangeInt fractionRange, out RangeInt exponentRange)
	    {
	        integerRange = default;
	        fractionRange = default;
	        exponentRange = default;
	        
	        var startIndex = index;
	        var c = utf16StringPtr[startIndex];

	        // Integer Part
	        if (c == (byte)'0')
	        {
	            index++;
	            if (index < length && ParsingUtils.IsAsciiDigit(utf16StringPtr[index]))
	            {
	                JsonOperationResult.LeadingZero(index, out result);
	                return false;
	            }
	        }
	        else if (c is >= '1' and <= '9')
	        {
	            index++;
	            while (index < length && ParsingUtils.IsAsciiDigit(utf16StringPtr[index]))
	                index++;
	        }
	        else
	        {
	            JsonOperationResult.InvalidIntegerPart(index, out result);
	            return false;
	        }
	        
	        integerRange = new RangeInt(startIndex, index - startIndex);

	        // Fractional Part
	        if (index < length && utf16StringPtr[index] == (byte)'.')
	        {
	            index++; // Skip dot
	            startIndex = index;

	            if (index >= length || !ParsingUtils.IsAsciiDigit(utf16StringPtr[index]))
	            {
	                JsonOperationResult.MissingFractionDigits(index, out result);
	                return false;
	            }
	            
	            while (index < length && ParsingUtils.IsAsciiDigit(utf16StringPtr[index]))
	                index++;
	            
	            fractionRange = new RangeInt(startIndex, index - startIndex);
	        }

	        // Exponent Part
	        if (index < length && utf16StringPtr[index] is 'e' or 'E')
	        {
	            index++; // Skip exponent symbol

	            if (index >= length)
	            {
	                JsonOperationResult.MissingExponentDigits(index, out result);
	                return false;
	            }

	            // Account for both optional '+' and '-' in JSON exponent
	            if (utf16StringPtr[index] is '-' or '+')
	                index++;

	            startIndex = index; // Start range specifically at the digits

	            if (index >= length || !ParsingUtils.IsAsciiDigit(utf16StringPtr[index]))
	            {
	                JsonOperationResult.InvalidExponentPart(index, out result);
	                return false;
	            }

	            while (index < length && ParsingUtils.IsAsciiDigit(utf16StringPtr[index]))
	                index++;
	            
	            exponentRange = new RangeInt(startIndex, index - startIndex);
	        }
	        
	        return true;
	    }

		/// <summary>
		/// Converts from a byte pointer to a long within the specified range.
		/// </summary>
		/// <param name="utf8StringPtr">Data buffer pointer.</param>
		/// <param name="integerRange">Byte range, within which whole number part is declared.</param>
		/// <param name="fractionRange">Byte range, within which fraction number part is declared.</param>
		/// <param name="exponentRange">Byte range, within which exponent number part is declared.</param>
		/// <returns>Parsed double value.</returns>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static double ParseFloat64(byte* utf8StringPtr, RangeInt integerRange, RangeInt fractionRange, RangeInt exponentRange)
		{
			var accumulator = 0.0;
			var decimalExponent = 0;

			// Integer part
			var integerEnd = integerRange.start + integerRange.length;
			for (var i = integerRange.start; i < integerEnd; i++)
				accumulator = accumulator * 10.0 + (utf8StringPtr[i] - '0');

			// Fractional part
			var fractionEnd = fractionRange.start + fractionRange.length;
			for (var i = fractionRange.start; i < fractionEnd; i++)
			{
				accumulator = accumulator * 10.0 + (utf8StringPtr[i] - '0');
				decimalExponent--; // Shift the decimal left for every fractional digit
			}

			if (exponentRange.length > 0)
			{
				// Exponent part
				var expAccumulator = 0;
            
				// Note: The '+' and '-' were skipped during range generation, but we must check 
				// the character *before* the exponent range to determine the sign.
				bool negative = utf8StringPtr[exponentRange.start - 1] == (byte)'-';
            
				var expEnd = exponentRange.start + exponentRange.length;
            
				for (var i = exponentRange.start; i < expEnd; i++)
					expAccumulator = expAccumulator * 10 + (utf8StringPtr[i] - '0');

				// Add the explicitly parsed digits to the decimal exponent
				decimalExponent += negative ? -expAccumulator : expAccumulator;
			}

			// Final exponent calculation
			if (decimalExponent != 0)
				accumulator *= math.pow(10.0, decimalExponent);

			return accumulator;
		}

		/// <summary>
		/// Converts from a char pointer to a long within the specified range.
		/// </summary>
		/// <param name="utf16StringPtr">Data buffer pointer.</param>
		/// <param name="integerRange">Char range, within which whole number part is declared.</param>
		/// <param name="fractionRange">Char range, within which fraction number part is declared.</param>
		/// <param name="exponentRange">Char range, within which exponent number part is declared.</param>
		/// <returns>Parsed double value.</returns>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static double ParseFloat64(char* utf16StringPtr, RangeInt integerRange, RangeInt fractionRange, RangeInt exponentRange)
		{
			var accumulator = 0.0;
			var decimalExponent = 0;

			// Integer part
			var integerEnd = integerRange.start + integerRange.length;
			for (var i = integerRange.start; i < integerEnd; i++)
				accumulator = accumulator * 10.0 + (utf16StringPtr[i] - '0');

			// Fractional part
			var fractionEnd = fractionRange.start + fractionRange.length;
			for (var i = fractionRange.start; i < fractionEnd; i++)
			{
				accumulator = accumulator * 10.0 + (utf16StringPtr[i] - '0');
				decimalExponent--; // Shift the decimal left for every fractional digit
			}

			if (exponentRange.length > 0)
			{
				// Exponent part
				var expAccumulator = 0;
            
				// Note: The '+' and '-' were skipped during range generation, but we must check 
				// the character *before* the exponent range to determine the sign.
				var negative = utf16StringPtr[exponentRange.start - 1] == '-';
            
				var expEnd = exponentRange.start + exponentRange.length;
            
				for (var i = exponentRange.start; i < expEnd; i++)
					expAccumulator = expAccumulator * 10 + (utf16StringPtr[i] - '0');

				// Add the explicitly parsed digits to the decimal exponent
				decimalExponent += negative ? -expAccumulator : expAccumulator;
			}

			// Final exponent calculation
			if (decimalExponent != 0)
				accumulator *= math.pow(10.0, decimalExponent);

			return accumulator;
		}

		#endregion
	}
}