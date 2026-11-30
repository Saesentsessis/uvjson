using System.Diagnostics;
using System.Globalization;
using Unity.Mathematics;

namespace Saesentsessis.Json.Schema.Utils
{
	public static class TimingUtils
	{
		private static string[] TimingPostfixes =
		{
			"us",
			"ms",
			"s"
		};
		
		public static double TicksToMicroseconds(long ticks)
		{
			return (double)(ticks * 1000L * 1000L) / Stopwatch.Frequency;
		}

		public static string FormatTicks(long ticks)
		{
			return FormatMicroseconds(TicksToMicroseconds(ticks));
		}

		public static string FormatMicroseconds(double value)
		{
			var postfixIndex = 0;
			
			while (value >= 1000.0)
			{
				value *= 0.001;
				postfixIndex++;
			}
			
			return value.ToString("000.00", CultureInfo.InvariantCulture) + TimingPostfixes[math.min(TimingPostfixes.Length, postfixIndex)];
		}

		public static string FormatPercent(double value)
		{
			return (value * 100.0).ToString("00.0", CultureInfo.InvariantCulture) + "%";
		}
	}
}