using System;

namespace Saesentsessis.Json.Schema
{
	[Flags]
	public enum JsonNumberOptions : byte
	{
		WholeNumber = 1 << 0,
		MinBound = 1 << 1,
		MaxBound = 1 << 2,
		InRange = MinBound | MaxBound
	}
}