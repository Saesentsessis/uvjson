using System;
using Saesentsessis.Json.Schema.Results;
using UnityEngine;

namespace Saesentsessis.Json.Schema.Validation.Implementations
{
	[Serializable]
	public sealed class IsLengthInRange : IJsonValidationRule
	{
		[SerializeField] private int min;
		[SerializeField] private int max;

		public IsLengthInRange()
		{
			min = 0;
			max = int.MaxValue;
		}

		public IsLengthInRange(int min, int max)
		{
			this.min = min;
			this.max = max;
		}
		
		public bool Process(ReadOnlySpan<char> data, out JsonOperationResult result)
		{
			if (data.Length < min)
			{
				// Last character of the stream should be pointed at
				JsonOperationResult.StreamOutOfRange(data.Length, min, max, out result);
				return false;
			}

			if (data.Length > max)
			{
				// Next character after the max should be pointed at
				JsonOperationResult.StreamOutOfRange(max + 1, max, min, out result);
				return false;
			}
			
			result = JsonOperationResult.Succeeded;
			return true;
		}

		public override string ToString()
		{
			return "[StreamLengthValidator]";
		}
	}
}