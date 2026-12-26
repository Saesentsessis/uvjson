using System.Runtime.CompilerServices;

namespace Saesentsessis.Json.Schema.Utils
{
	/// <summary>
	/// The first 19 significant digits of a decimal number of any length, and the power of ten they stand at.
	/// </summary>
	internal struct DecimalMantissa
	{
		// First 19 digits of 2^1024 - 2^970: from there on, the nearest double is infinity
		private const ulong OverflowDigits = 1_797_693_134_862_315_807;
		private const int LargestMagnitude = 308;

		// Below half of the smallest double (4.9E-324)
		private const int SmallestMagnitude = -325;

		private ulong _digits;
		private int _count;
		private long _exponent;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void AddWhole(int digit)
		{
			if (_count == Int64Parser.MaxDigits)
				_exponent++;
			else
				Append(digit);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void AddFraction(int digit)
		{
			if (_count == Int64Parser.MaxDigits)
				return;

			Append(digit);
			_exponent--;
		}

		/// <summary>The number times 10^<paramref name="exponent"/>.</summary>
		public double Scale(long exponent)
		{
			if (_count == 0)
				return 0.0;

			exponent += _exponent;

			// The power of ten of the first digit
			var magnitude = exponent + _count - 1;

			if (magnitude > LargestMagnitude)
				return double.PositiveInfinity;

			if (magnitude < SmallestMagnitude)
				return 0.0;

			if (magnitude < LargestMagnitude)
				return NumberParsingUtils.ScaleByPowerOfTen(_digits, (int)exponent);

			// Up to the largest double, where the scaling's own rounding could reach infinity
			var digits = _digits;

			for (var i = _count; i < Int64Parser.MaxDigits; i++)
				digits *= 10;

			if (digits > OverflowDigits)
				return double.PositiveInfinity;

			var value = NumberParsingUtils.ScaleByPowerOfTen(_digits, (int)exponent);

			return value > double.MaxValue ? double.MaxValue : value;
		}

		// Leading zeros aren't significant
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void Append(int digit)
		{
			_digits = _digits * 10 + (ulong)digit;

			if (_digits != 0)
				_count++;
		}
	}
}
