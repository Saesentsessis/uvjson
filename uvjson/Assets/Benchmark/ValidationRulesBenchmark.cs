using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Saesentsessis.Tests.Json.Schema
{
	public class ValidationRulesBenchmark : MonoBehaviour
	{
		[SerializeField, Min(1)] private int iterations = 128;

		[Space]
		[SerializeField] private TextAsset[] textInputs;
		[SerializeField, HideInInspector] private BenchmarkStats stats;
		[SerializeField, HideInInspector] private BenchmarkResult[] resultsA;
		[SerializeField, HideInInspector] private BenchmarkResult[] resultsB;
		
		[SerializeReference, SubclassSelector] private IJsonValidationRule[] rulesA;
		[SerializeReference, SubclassSelector] private IJsonValidationRule[] rulesB;
		
		[SerializeReference, SubclassSelector] private IJsonUtf8ValidationRule[] rulesAUtf8;
		[SerializeReference, SubclassSelector] private IJsonUtf8ValidationRule[] rulesBUtf8;

		private string[] _textsUtf16;
		private NativeArray<NativeArray<byte>> _textsUtf8;
		
		public BenchmarkStats Stats => stats;
		
		[ContextMenu(nameof(RunBenchmarks))]
		private void RunBenchmarks()
		{
			if (textInputs.Length == 0)
			{
				Debug.LogWarning("No inputs provided for benchmarking.");
				return;
			}

			if (rulesA.Length == 0)
			{
				Debug.LogWarning("No rules provided inside variant A.");
				return;
			}

			if (rulesB.Length == 0)
			{
				Debug.LogWarning("No rules provided inside variant B.");
				return;
			}

			if ((long)iterations * textInputs.Length > int.MaxValue / 2)
			{
				Debug.LogError($"Unable to perform tests with such volume of iterations. Max available iteration count for current configuration is {int.MaxValue / textInputs.Length}.");
				return;
			}

			_textsUtf16 = new string[textInputs.Length];

			for (var i = textInputs.Length - 1; i >= 0; i--)
			{
				_textsUtf16[i] = textInputs[i].text;
				// _textsUtf8[i] = textInputs[i].GetData<byte>();
			}

			var startTimestamp = Stopwatch.GetTimestamp();
			ExecuteWarmup();
			var endTimestamp = Stopwatch.GetTimestamp();
			stats.warmupTime = endTimestamp - startTimestamp;

			var halfLength = iterations * textInputs.Length;
			var samples = new NativeArray<long>(halfLength * 2, Allocator.TempJob,
				NativeArrayOptions.UninitializedMemory);
			var sampleOffsets = new NativeArray<int>(textInputs.Length, Allocator.TempJob,
				NativeArrayOptions.UninitializedMemory);
			var errors = new IterationResult[halfLength * 2];
			var errorCount = 0;

			try
			{
				for (var i = textInputs.Length - 1; i >= 0; i--)
					sampleOffsets[i] = i * iterations;

				var managedSamples = samples.Slice(0, halfLength);
				var unmanagedSamples = samples.Slice(halfLength, halfLength);

				startTimestamp = Stopwatch.GetTimestamp();
				stats.effectiveTimeA = Execute(rulesA, managedSamples, sampleOffsets, errors, ref errorCount);
				endTimestamp = Stopwatch.GetTimestamp();
				stats.rawTimeA = endTimestamp - startTimestamp;
				
				startTimestamp = Stopwatch.GetTimestamp();
				stats.effectiveTimeB = Execute(rulesB, unmanagedSamples, sampleOffsets, errors, ref errorCount);
				endTimestamp = Stopwatch.GetTimestamp();
				stats.rawTimeB = endTimestamp - startTimestamp;

				resultsA = ProcessResults(managedSamples, sampleOffsets);
				resultsB = ProcessResults(unmanagedSamples, sampleOffsets);
			}
			finally
			{
				samples.Dispose();
				sampleOffsets.Dispose();
			}

			while (errorCount > 0)
			{
				errorCount--;

				ref readonly var data = ref errors[errorCount];
				
				var input = textInputs[data.InputIndex];
				var text = _textsUtf16[data.InputIndex];
				
				Debug.Log($"[{input.name}:{data.Iteration}] {data.Rule}: {data.Result.ToFixedString(text)}");
			}

			_textsUtf16 = null;
		}

		private void ExecuteWarmup()
		{
			foreach (var text in _textsUtf16)
			{
				var span = text.AsSpan();
				
				foreach (var rule in rulesA)
					rule?.Process(span, out _);

				foreach (var rule in rulesB)
					rule?.Process(span, out _);
			}

			foreach (var utf8Buffer in _textsUtf8)
			{
				var span = utf8Buffer.AsReadOnlySpan();
				
				foreach (var rule in rulesAUtf8)
					rule?.Process(span, out _);

				foreach (var rule in rulesBUtf8)
					rule?.Process(span, out _);
			}
		}

		// private long Execute(IJsonUtf8ValidationRule[] rules, NativeSlice<long> samples, NativeArray<int> offsets,
		// 	IterationResult[] errors, ref int errorCount)
		// {
		// 	var accumulator = 0L;
		// 	
		// 	for (var iteration = 0; iteration < iterations; iteration++)
		// 	{
		// 		for (var inputIndex = textInputs.Length - 1; inputIndex >= 0; inputIndex--)
		// 		{
		// 			var text = _textsUtf8[inputIndex];
		// 			
		// 			var span = text.AsSpan();
		// 			
		// 			var startTimestamp = Stopwatch.GetTimestamp();
		// 			
		// 			foreach (var rule in rules)
		// 			{
		// 				if (rule?.Process(span, out var error) ?? true)
		// 					continue;
		//
		// 				errors[errorCount++] = new IterationResult(inputIndex, rule, iteration, error);
		// 				break;
		// 			}
		// 			
		// 			var endTimestamp = Stopwatch.GetTimestamp();
		//
		// 			var delta = endTimestamp - startTimestamp;
		// 			accumulator += delta;
		// 			samples[offsets[inputIndex] + iteration] = delta;
		// 		}
		// 	}
		//
		// 	return accumulator;
		// }

		private long Execute(IJsonValidationRule[] rules, NativeSlice<long> samples, NativeArray<int> offsets,
			IterationResult[] errors, ref int errorCount)
		{
			var accumulator = 0L;
			
			for (var iteration = 0; iteration < iterations; iteration++)
			{
				for (var inputIndex = textInputs.Length - 1; inputIndex >= 0; inputIndex--)
				{
					var text = _textsUtf16[inputIndex];
					
					var span = text.AsSpan();
					
					var startTimestamp = Stopwatch.GetTimestamp();
					
					foreach (var rule in rules)
					{
						if (rule?.Process(span, out var error) ?? true)
							continue;

						errors[errorCount++] = new IterationResult(inputIndex, rule, iteration, error);
						break;
					}
					
					var endTimestamp = Stopwatch.GetTimestamp();

					var delta = endTimestamp - startTimestamp;
					accumulator += delta;
					samples[offsets[inputIndex] + iteration] = delta;
				}
			}

			return accumulator;
		}

		private BenchmarkResult[] ProcessResults(NativeSlice<long> samples, NativeArray<int> offsets)
		{
			var results = new BenchmarkResult[textInputs.Length];

			for (var i = textInputs.Length - 1; i >= 0; i--)
			{
				var input = textInputs[i];
				var text = _textsUtf16[i];
				ref var result = ref results[i];

				var sampleSlice = samples.Slice(offsets[i], iterations);
				
				result.name = $"{input.name} ({text.Length} sym)";
				result.samples = sampleSlice.ToArray();

				var accumulator = 0L;
				var min = long.MaxValue;
				var max = long.MinValue;
				
				sampleSlice.Sort();

				for (var sampleIndex = sampleSlice.Length - 1; sampleIndex >= 0; sampleIndex--)
				{
					var sample = sampleSlice[sampleIndex];

					accumulator += sample;
					min = math.min(sample, min);
					max = math.max(sample, max);
				}

				result.totalTime = accumulator;
				result.averageTime = accumulator / iterations;
				result.minTime = min;
				result.maxTime = max;
				result.medianTime = sampleSlice[math.max(sampleSlice.Length / 2, 0)];
			}
			
			return results;
		}
		
		[Serializable]
		public struct BenchmarkResult
		{
			public string name;
			public long[] samples;
			public long averageTime;
			public long medianTime;
			public long minTime;
			public long maxTime;
			public long totalTime;
		}

		[Serializable]
		public struct BenchmarkStats
		{
			public long warmupTime;
			public long rawTimeA;
			public long effectiveTimeA;
			public long rawTimeB;
			public long effectiveTimeB;
		}

		[StructLayout(LayoutKind.Sequential)]
		private readonly struct IterationResult
		{
			public readonly JsonOperationResult Result;
			public readonly IJsonValidationRule Rule;
			public readonly int InputIndex;
			public readonly int Iteration;

			public IterationResult(int inputIndex, IJsonValidationRule rule, int iteration, JsonOperationResult result)
			{
				InputIndex = inputIndex;
				Rule = rule;
				Result = result;
				Iteration = iteration;
			}
		}
	}
}