using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Results;
using Unity.Mathematics;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Utils
{
	internal static unsafe class NumberParsingUtils
	{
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
	                JsonOperationResult.MissingExponentDigits(index, out result);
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
	                JsonOperationResult.MissingExponentDigits(index, out result);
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
			// Up to 19 digits are exact in a ulong, so the conversion to a double is the only rounding before the
			// scaling, and an exponent of two digits can't leave the range of a double
			if (integerRange.length + fractionRange.length > Int64Parser.MaxDigits || exponentRange.length > 2)
				return ParseFloat64Slow(utf8StringPtr, integerRange, fractionRange, exponentRange);

			var mantissa = (double)ParseMantissa(utf8StringPtr, integerRange, fractionRange);

			// Every fractional digit shifts the decimal left
			var decimalExponent = -fractionRange.length;

			if (exponentRange.length > 0)
			{
				var exponent = (int)Int64Parser.ParseDigits(utf8StringPtr + exponentRange.start, exponentRange.length);

				// The sign was skipped, so look before the digits
				decimalExponent += utf8StringPtr[exponentRange.start - 1] == '-' ? -exponent : exponent;
			}

			return decimalExponent != 0 ? ScaleByPowerOfTen(mantissa, decimalExponent) : mantissa;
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
			// Up to 19 digits are exact in a ulong, so the conversion to a double is the only rounding before the
			// scaling, and an exponent of two digits can't leave the range of a double
			if (integerRange.length + fractionRange.length > Int64Parser.MaxDigits || exponentRange.length > 2)
				return ParseFloat64Slow((ushort*)utf16StringPtr, integerRange, fractionRange, exponentRange);

			var mantissa = (double)ParseMantissa((ushort*)utf16StringPtr, integerRange, fractionRange);

			// Every fractional digit shifts the decimal left
			var decimalExponent = -fractionRange.length;

			if (exponentRange.length > 0)
			{
				var exponent = (int)Int64Parser.ParseDigits((ushort*)utf16StringPtr + exponentRange.start, exponentRange.length);

				// The sign was skipped, so look before the digits
				decimalExponent += utf16StringPtr[exponentRange.start - 1] == '-' ? -exponent : exponent;
			}

			return decimalExponent != 0 ? ScaleByPowerOfTen(mantissa, decimalExponent) : mantissa;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong ParseMantissa(byte* digits, RangeInt integerRange, RangeInt fractionRange)
		{
			var mantissa = (ulong)Int64Parser.ParseDigits(digits + integerRange.start, integerRange.length);

			if (fractionRange.length > 0)
				mantissa = mantissa * WholePowersOfTen[fractionRange.length] +
				           (ulong)Int64Parser.ParseDigits(digits + fractionRange.start, fractionRange.length);

			return mantissa;
		}

		/// <summary>
		/// Any valid number: its first 19 significant digits, scaled. Infinity where the nearest double is.
		/// </summary>
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static double ParseFloat64Slow(byte* digits, RangeInt integerRange, RangeInt fractionRange, RangeInt exponentRange)
		{
			var mantissa = default(DecimalMantissa);

			for (var i = integerRange.start; i < integerRange.end; i++)
				mantissa.AddWhole(digits[i] - '0');

			for (var i = fractionRange.start; i < fractionRange.end; i++)
				mantissa.AddFraction(digits[i] - '0');

			var exponent = 0L;

			// Saturated well past any number of digits an input can have
			for (var i = exponentRange.start; i < exponentRange.end; i++)
				exponent = math.min(exponent * 10 + (digits[i] - '0'), 1L << 40);

			if (exponentRange.length > 0 && digits[exponentRange.start - 1] == '-')
				exponent = -exponent;

			return mantissa.Scale(exponent);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong ParseMantissa(ushort* digits, RangeInt integerRange, RangeInt fractionRange)
		{
			var mantissa = (ulong)Int64Parser.ParseDigits(digits + integerRange.start, integerRange.length);

			if (fractionRange.length > 0)
				mantissa = mantissa * WholePowersOfTen[fractionRange.length] +
				           (ulong)Int64Parser.ParseDigits(digits + fractionRange.start, fractionRange.length);

			return mantissa;
		}

		/// <summary>
		/// Any valid number: its first 19 significant digits, scaled. Infinity where the nearest double is.
		/// </summary>
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static double ParseFloat64Slow(ushort* digits, RangeInt integerRange, RangeInt fractionRange, RangeInt exponentRange)
		{
			var mantissa = default(DecimalMantissa);

			for (var i = integerRange.start; i < integerRange.end; i++)
				mantissa.AddWhole(digits[i] - '0');

			for (var i = fractionRange.start; i < fractionRange.end; i++)
				mantissa.AddFraction(digits[i] - '0');

			var exponent = 0L;

			// Saturated well past any number of digits an input can have
			for (var i = exponentRange.start; i < exponentRange.end; i++)
				exponent = math.min(exponent * 10 + (digits[i] - '0'), 1L << 40);

			if (exponentRange.length > 0 && digits[exponentRange.start - 1] == '-')
				exponent = -exponent;

			return mantissa.Scale(exponent);
		}

		private static readonly ulong[] WholePowersOfTen =
		{
			1, 10, 100, 1_000, 10_000, 100_000, 1_000_000, 10_000_000, 100_000_000, 1_000_000_000, 10_000_000_000,
			100_000_000_000, 1_000_000_000_000, 10_000_000_000_000, 100_000_000_000_000, 1_000_000_000_000_000,
			10_000_000_000_000_000, 100_000_000_000_000_000, 1_000_000_000_000_000_000, 10_000_000_000_000_000_000
		};

		// Every power of ten up to 1e22 is exact in a double (5^22 < 2^53)
		private static readonly double[] ExactPowersOfTen =
		{
			1e0, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11,
			1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18, 1e19, 1e20, 1e21, 1e22
		};

		/// <summary>
		/// <paramref name="value"/> × 10^<paramref name="exponent"/>. Up to 22 either way it's one correctly rounded
		/// multiplication or division by an exact power; beyond that, <c>math.pow</c> (out of line).
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static double ScaleByPowerOfTen(double value, int exponent)
		{
			// Zero stays zero: 0 × pow(10, 400) is 0 × infinity, a NaN that passes every bound comparison
			if (value == 0.0)
				return 0.0;

			if (exponent >= 0)
			{
				if (exponent <= 22)
					return value * ExactPowersOfTen[exponent];
			}
			else if (exponent >= -22)
				return value / ExactPowersOfTen[-exponent];

			return ScaleByPowerOfTenSlow(value, exponent);
		}

		/// <summary><paramref name="value"/> / 10^<paramref name="exponent"/>, for 0 to 22.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static double DivideByPowerOfTen(double value, int exponent) => value / ExactPowersOfTen[exponent];

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static double ScaleByPowerOfTenSlow(double value, int exponent)
		{
			// pow(10, -340) is zero, though 1e18 times that isn't
			if (exponent < -300)
			{
				value *= 1e-300;
				exponent += 300;
			}

			return value * math.pow(10.0, exponent);
		}

		#endregion
	}
}