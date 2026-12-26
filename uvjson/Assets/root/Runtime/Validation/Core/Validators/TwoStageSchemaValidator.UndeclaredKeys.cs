using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Saesentsessis.Json.Schema.Validation.Core.Duplicates;
using Unity.Burst.CompilerServices;

namespace Saesentsessis.Json.Schema.Validation.Core.Validators
{
	// Keys that no schema declares: only a duplicate is an error
	internal unsafe partial struct TwoStageSchemaValidator<TUnits, TSource>
	{
		/// <summary>
		/// A key that the schema doesn't declare, against the others of the object <paramref name="frame"/>.
		/// <paramref name="next"/> is the token after it. False after writing the error.
		/// </summary>
		/// <remarks>Ways to be done with it, the usual ones first: it is the next key of an earlier object that began the same
		/// (<see cref="JsonRememberedObjects"/>), it is short and new to the set, or <see cref="AddAnyKey"/>.</remarks>
		[MethodImpl(MethodImplOptions.NoInlining)]
		private bool AddUndeclaredKey(int start, int next, JsonSchemaFrame* frame)
		{
			// A declared key after all, and MatchKey has noted it
			if (Hint.Unlikely((frame->Flags & JsonSchemaFrame.IsAnyValue) != 0))
			{
				frame->Flags &= unchecked((byte)~JsonSchemaFrame.IsAnyValue);
				return true;
			}

			// Whitespace before the colon
			if (Hint.Unlikely(default(TUnits).Load(_data, next - 1) != '"'))
				return AddUndeclaredKey(start, JsonTextSearch<TUnits>.AfterQuoteBefore(_data, next), frame);

			var end = next;

			if ((frame->Flags & JsonSchemaFrame.HasScope) == 0)
			{
				if (CanBeRemembered(frame))
				{
					var index = (int)frame->NextProperty;

					if (index == 0)
						frame->Seen = FindRemembered(start, end);

					var keys = _seenSet->Remembered.KeysOf((int)(uint)frame->Seen);

					if (Hint.Likely(index < keys[0]) &&
					    Hint.Likely(JsonSeenValues<TUnits>.IsSameKey(_data, _length, keys[index + 1], start, end)))
					{
						frame->NextProperty = (ushort)(index + 1);
						return true;
					}

					if (index > 0 && AddMatchedKeys(keys + 1, index, start, frame) == false)
						return false;
				}

				if (OpenScope(start, frame) == false)
					return false;
			}

			return Hint.Likely(JsonSeenValues<TUnits>.TryAddPlainKey(_data, _length, start, end, _seenSet)) ||
			       AddAnyKey(start, end);
		}

		// The outermost object is the only one of its kind. Objects with a schema use the frame's fields for its properties
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private bool CanBeRemembered(JsonSchemaFrame* frame) => frame->Kind == SkipObjectFrame && frame != _frames;

		// The slot of an object's first key, in the high half, and the earlier object to compare it with
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private ulong FindRemembered(int start, int end)
		{
			// Too close to the end of the input for another object to follow
			if (Hint.Unlikely(_length - start <= 8))
				return 0;

			var slot = JsonRememberedObjects.SlotOf(JsonSeenValues<TUnits>.FirstUnits(_data, start, end));
			return (ulong)slot << 32 | (uint)_seenSet->Remembered.Find(slot);
		}

		/// <summary>
		/// The object isn't like the earlier one after all: adds the keys that were the same, by their positions in the earlier
		/// one. They are distinct, so this only fails if the set is full, at the key at <paramref name="start"/>.
		/// </summary>
		[MethodImpl(MethodImplOptions.NoInlining)]
		private bool AddMatchedKeys(int* keys, int count, int start, JsonSchemaFrame* frame)
		{
			if (OpenScope(start, frame) == false)
				return false;

			for (var i = 0; i < count; i++)
			{
				var end = JsonTextSearch<TUnits>.EndOfText(_data, _length, keys[i] + 1) + 1;

				if (Hint.Likely(JsonSeenValues<TUnits>.TryAddPlainKey(_data, _length, keys[i], end, _seenSet)))
					continue;

				if (AddAnyKey(keys[i], end) == false)
				{
					JsonOperationResult.SeenCapacityExceeded(start, _seenSet->Capacity, out *_result);
					return false;
				}
			}

			return true;
		}

		/// <summary>Any key, into the open scope: long, with escapes, or perhaps a duplicate.</summary>
		[MethodImpl(MethodImplOptions.NoInlining)]
		private bool AddAnyKey(int start, int end)
		{
			return JsonSeenValues<TUnits>.AddKey(_data, _length, start, end, _seenSet, _result);
		}
	}
}
