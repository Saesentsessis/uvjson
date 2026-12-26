using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Unity.Burst.CompilerServices;

namespace Saesentsessis.Json.Schema.Validation.Core.Structure
{
	/// <summary>
	/// Structurals from a window that stage 1 fills <see cref="JsonStructuralStream{TUnits}.WindowBlocks"/> blocks at
	/// a time, so the vector loop and the branchy stage 2 run separately.
	/// </summary>
	internal unsafe struct JsonStructuralIndexSource<TUnits> : IStructuralSource<TUnits> where TUnits : struct, ICodeUnits
	{
		private JsonStructuralStream<TUnits>* _stream;
		private uint* _window;
		private uint* _read;
		private uint* _end;
		private uint _length;

		public void Initialize(JsonStructuralStream<TUnits>* stream, uint* window, int length)
		{
			_stream = stream;
			_window = window;
			_read = window;
			_end = window;
			_length = (uint)length;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public uint Next()
		{
			if (Hint.Unlikely(_read == _end))
			{
				_end = _stream->Refill(_window);
				_read = _window;

				if (_read == _end)
					return _length;
			}

			return *_read++;
		}
	}
}
