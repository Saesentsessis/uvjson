using System;

namespace Saesentsessis.Json.Schema
{
	[Flags]
	public enum JsonStringOptions : ushort
	{
		CanBeEmpty = 1 << 0,
		MinLength = 1 << 1,
		MaxLength = 1 << 2,
		InRange = MinLength | MaxLength
	}
}