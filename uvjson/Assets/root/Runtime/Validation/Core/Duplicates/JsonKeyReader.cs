using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Utils;
using Saesentsessis.Json.Schema.Validation.Core.Characters;

namespace Saesentsessis.Json.Schema.Validation.Core.Duplicates
{
	/// <summary>
	/// Reads a key of the input as the schema stores it: UTF-8, escapes decoded. The key must be valid
	/// (<see cref="JsonSchemaLeaves{TUnits}.SkipKey"/>).
	/// </summary>
	internal unsafe struct JsonKeyReader<TUnits> where TUnits : struct, ICodeUnits
	{
		private readonly byte* _data;
		private readonly int _end;
		private int _index;

		// The rest of a character, lowest byte first. None of these bytes is 0
		private uint _pending;

		/// <param name="start">The first unit after the opening quote.</param>
		/// <param name="end">The closing quote.</param>
		public JsonKeyReader(byte* data, int start, int end)
		{
			_data = data;
			_index = start;
			_end = end;
			_pending = 0;
		}

		/// <summary>The FNV-1a hash of the whole key, as in <see cref="Runtime.RuntimeJsonSchemaProperty.KeyHash"/>.</summary>
		public static int Hash(byte* data, int start, int end)
		{
			var reader = new JsonKeyReader<TUnits>(data, start, end);
			var hash = StringUtils.FNV64Offset;

			for (var c = reader.Next(); c >= 0; c = reader.Next())
				hash = (hash ^ (ulong)c) * StringUtils.FNV64Prime;

			return (int)hash;
		}

		/// <summary>The whole key is the <paramref name="length"/> bytes at <paramref name="key"/>.</summary>
		public static bool Equals(byte* data, int start, int end, byte* key, int length)
		{
			var reader = new JsonKeyReader<TUnits>(data, start, end);

			for (var i = 0; i < length; i++)
			{
				if (reader.Next() != key[i])
					return false;
			}

			return reader.Next() < 0;
		}

		/// <summary>The next byte, or -1 at the end.</summary>
		public int Next()
		{
			if (_pending != 0)
			{
				var next = (int)(_pending & 0xFF);
				_pending >>= 8;
				return next;
			}

			if (_index >= _end)
				return -1;

			var units = default(TUnits);
			var c = units.Load(_data, _index++);

			if (c == '\\')
				c = ReadEscape();
			else if (units.BytesPerUnit == 1)
				return c;
			else if ((uint)(c - 0xD800) < 0x800u)
				c = Combine(c, units.Load(_data, _index++));

			return Encode(c);
		}

		// The character of the escape whose backslash was just read
		private int ReadEscape()
		{
			var c = default(TUnits).Load(_data, _index++);

			switch (c)
			{
				case 'b': return 0x08;
				case 't': return 0x09;
				case 'n': return 0x0A;
				case 'f': return 0x0C;
				case 'r': return 0x0D;
				case 'u': break;
				default: return c;
			}

			var code = ReadHex4();

			if ((uint)(code - 0xD800) >= 0x800u)
				return code;

			// A high surrogate: a low one's escape follows
			_index += 2;
			return Combine(code, ReadHex4());
		}

		private int ReadHex4()
		{
			var code = 0;

			for (var i = 0; i < 4; i++)
			{
				var c = default(TUnits).Load(_data, _index++);
				code = (code << 4) | (c <= '9' ? c - '0' : (c | 0x20) - 'a' + 10);
			}

			return code;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int Combine(int high, int low) => 0x10000 + ((high - 0xD800) << 10) + (low - 0xDC00);

		// The first UTF-8 byte of a character; the others become pending
		private int Encode(int c)
		{
			if (c < 0x80)
				return c;

			var last = 0x80u | ((uint)c & 0x3F);

			if (c < 0x800)
			{
				_pending = last;
				return 0xC0 | (c >> 6);
			}

			var third = 0x80u | ((uint)(c >> 6) & 0x3F);

			if (c < 0x10000)
			{
				_pending = third | last << 8;
				return 0xE0 | (c >> 12);
			}

			_pending = 0x80u | ((uint)(c >> 12) & 0x3F) | third << 8 | last << 16;
			return 0xF0 | (c >> 18);
		}
	}
}
