using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Jobs;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Utils;
using Saesentsessis.Json.Schema.Validation;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	[BurstCompile]
	public class WholeNumberParsingTests
	{
		private const string ArrayOfWholeNumbersPath = "Tests/Editor/Test Data/array_of_whole_numbers_all.json";
		private const string WholeNumbersPath = "Tests/Editor/Test Data/whole_numbers.csv";

		[Test]
		[TestCase(WholeNumbersPath)]
		public unsafe void WholeNumbers_Utf8_ParsedCorrectly(string relativePath)
		{
			const int bufferSize = 4096;
			
			Assert.That(string.IsNullOrEmpty(relativePath) == false, "Relative path is empty.");
			var absolutePath = TestUtils.GetPackageFilePath(relativePath);
			
			using var utf8Buffer = TestUtils.FileOpenRead(absolutePath, allocator: Allocator.Temp);
			using var block = new MemoryBlock(bufferSize, JobsUtility.CacheLineSize, Allocator.Temp);

			var commaIndices = (int*)block.Ptr;
			*commaIndices = -1;
			
			var timestamp = Stopwatch.GetTimestamp();
			
			ParsingUtils.FindSymbolIndices(utf8Buffer.Ptr, utf8Buffer.ByteSize, commaIndices + 1,
				(bufferSize - 1) / sizeof(int), (byte)',', out var commaIndicesWritten);
			
			commaIndicesWritten++;
			
			Debug.Log($"[FindSymbolIndices] Took {new TimeSpan(Stopwatch.GetTimestamp() - timestamp)}. Found {commaIndicesWritten}.");
			
			using var numbersUnmanaged = new NativeList<long>(commaIndicesWritten + 1, Allocator.Temp);

			timestamp = Stopwatch.GetTimestamp();
			
			for (var numberIndex = 0; numberIndex < commaIndicesWritten; numberIndex++)
			{
				var startIndex = commaIndices[numberIndex] + 1;
				var length = utf8Buffer.ByteSize - startIndex;
				
				if (Int64Parser.TryParse(utf8Buffer.Ptr + startIndex, length, out var result) == false)
					continue;
			
				numbersUnmanaged.AddNoResize(result);
			}
			
			Debug.Log($"[Int64Parser] Parsing of {commaIndicesWritten} numbers took {new TimeSpan(Stopwatch.GetTimestamp() - timestamp)}");

			using var charBlock = new MemoryBlock(utf8Buffer.ByteLength * 2, JobsUtility.CacheLineSize, Allocator.Temp);
			var utf16Span = new Span<char>(charBlock.Ptr, utf8Buffer.ByteLength);
			Encoding.UTF8.GetChars(utf8Buffer.AsSpan(), utf16Span);
			var numbersManaged = new List<long>(commaIndicesWritten + 1);

			timestamp = Stopwatch.GetTimestamp();
			
			for (var numberIndex = 1; numberIndex < commaIndicesWritten; numberIndex++)
			{
				var startIndex = commaIndices[numberIndex - 1] + 1;
				var length = commaIndices[numberIndex] - startIndex;

				var slice = utf16Span.Slice(startIndex, length);
				
				if (long.TryParse(slice, out var result) == false)
					continue;

				numbersManaged.Add(result);
			}

			var lastSlice = utf16Span[(commaIndices[commaIndicesWritten - 1] + 1)..];

			if (long.TryParse(lastSlice, out var last))
				numbersManaged.Add(last);
			
			Debug.Log($"[System.Int64] Parsing of {commaIndicesWritten} numbers took {new TimeSpan(Stopwatch.GetTimestamp() - timestamp)}");
			
			Assert.That(numbersUnmanaged.Length == numbersManaged.Count, $"Reference array length does not math with parsed array length (ref {numbersManaged.Count} != pars {numbersUnmanaged.Length})");

			for (var numberIndex = numbersUnmanaged.Length - 1; numberIndex >= 0; numberIndex--)
				Assert.AreEqual(numbersUnmanaged[numberIndex], numbersManaged[numberIndex],
					$"Parsed number at index {numberIndex} does not match with a reference (pars: {numbersUnmanaged[numberIndex]}, ref: {numbersManaged[numberIndex]})");
		}
		
		[Test]
		[TestCase(WholeNumbersPath)]
		public unsafe void WholeNumbers_Utf16_ParsedCorrectly(string relativePath)
		{
			const int bufferSize = 4096;
			
			Assert.That(string.IsNullOrEmpty(relativePath) == false, "Relative path is empty.");
			var absolutePath = TestUtils.GetPackageFilePath(relativePath);
		
			var utf16Str = File.ReadAllText(absolutePath);
			using var block = new MemoryBlock(bufferSize, JobsUtility.CacheLineSize, Allocator.Temp);
		
			var commaIndices = (int*)block.Ptr;
			*commaIndices = -1;

			fixed (char* utf16Ptr = utf16Str)
			{
				var timestamp = Stopwatch.GetTimestamp();
				
				ParsingUtils.FindSymbolIndices((ushort*)utf16Ptr, utf16Str.Length, commaIndices + 1,
					(bufferSize - 1) / sizeof(int), ',', out var commaIndicesWritten);

				commaIndicesWritten++;
				
				Debug.Log($"[FindSymbolIndices] Took {new TimeSpan(Stopwatch.GetTimestamp() - timestamp)}. Found {commaIndicesWritten}.");

				using var numbersUnmanaged = new NativeList<long>(commaIndicesWritten + 1, Allocator.Temp);

				timestamp = Stopwatch.GetTimestamp();

				for (var numberIndex = 0; numberIndex < commaIndicesWritten; numberIndex++)
				{
					var startIndex = commaIndices[numberIndex] + 1;
					var length = utf16Str.Length - startIndex;
					
					if (Int64Parser.TryParse((ushort*)utf16Ptr + startIndex, length, out var result) == false)
						continue;

					numbersUnmanaged.AddNoResize(result);
				}

				Debug.Log($"[Int64Parser] Parsing of {commaIndicesWritten} numbers took {new TimeSpan(Stopwatch.GetTimestamp() - timestamp)}.");
				
				var utf16Span = new Span<char>(utf16Ptr, utf16Str.Length);
				var numbersManaged = new List<long>(commaIndicesWritten + 1);

				timestamp = Stopwatch.GetTimestamp();

				for (var numberIndex = 1; numberIndex < commaIndicesWritten; numberIndex++)
				{
					var startIndex = commaIndices[numberIndex - 1] + 1;
					var length = commaIndices[numberIndex] - startIndex;

					var slice = utf16Span.Slice(startIndex, length);

					if (long.TryParse(slice, out var result) == false)
						continue;

					numbersManaged.Add(result);
				}

				var lastSlice = utf16Span[(commaIndices[commaIndicesWritten - 1] + 1)..];

				if (long.TryParse(lastSlice, out var last))
					numbersManaged.Add(last);

				Debug.Log($"[System.Int64] Parsing of {commaIndicesWritten} numbers took {new TimeSpan(Stopwatch.GetTimestamp() - timestamp)}.");

				Assert.That(numbersUnmanaged.Length == numbersManaged.Count,
					$"Reference array length does not math with parsed array length (ref {numbersManaged.Count} != pars {numbersUnmanaged.Length})");

				for (var numberIndex = numbersUnmanaged.Length - 1; numberIndex >= 0; numberIndex--)
					Assert.AreEqual(numbersUnmanaged[numberIndex], numbersManaged[numberIndex],
						$"Parsed number at index {numberIndex} does not match with a reference (pars: {numbersUnmanaged[numberIndex]}, ref: {numbersManaged[numberIndex]})");
			}
		}
		
		[Test]
		[TestCase(ArrayOfWholeNumbersPath)]
		public unsafe void ArrayOfWholeNumbers_IsValid(string relativePath)
		{
			Assert.That(string.IsNullOrEmpty(relativePath) == false, "Relative path is empty.");
			var absolutePath = TestUtils.GetPackageFilePath(relativePath);

			using var utf8Buffer = TestUtils.FileOpenRead(absolutePath);
			using var result = new NativeReference<JsonOperationResult>(Allocator.TempJob);
			using var context = new JsonValidationContext(JsonValidationContext.DefaultMaxDepth, Allocator.TempJob);
			
			var job = new ValidateJsonUtf8Job
			{
				DataPtr = utf8Buffer.Ptr,
				Length = utf8Buffer.ElementLength,
				Result = result,
				Context = context
			};
			
			job.RunByRef();
			
			Assert.That(result.Value.ErrorCode == JsonOperationError.None, result.Value.ToFixedString(utf8Buffer.Ptr, utf8Buffer.ElementLength).ToString());
		}
	}

	public unsafe struct MemoryArena : IDisposable
	{
		private void* _ptr;
		private int _current;
		private int _capacity;
		private Allocator _allocator;

		public MemoryArena(int byteSize, int alignment, Allocator allocator)
		{
			_ptr = UnsafeUtility.Malloc(byteSize, alignment, allocator);
			_capacity = byteSize;
			_current = 0;
			_allocator = allocator;
		}

		public void* Ptr => _ptr;

		public T* Rent<T>() where T : unmanaged
		{
			var byteSize = sizeof(T);

			if (_capacity - byteSize > _current)
				return null;

			_current += byteSize;
			return (T*)((byte*)_ptr + _current) - 1;
		}
		
		public T* Rent<T>(int count) where T : unmanaged
		{
			var byteSize = (long)sizeof(T) * count;
			
			if (_capacity - byteSize > _current)
				return null;
			
			_current += (int)byteSize;
			return (T*)((byte*)_ptr + (_current - byteSize));
		}

		public void Clear()
		{
			_current = 0;
		}

		public void Dispose()
		{
			UnsafeUtility.Free(_ptr, _allocator);
			
			_ptr = null;
			_capacity = _current = 0;
			_allocator = default;
		}
	}

	public unsafe struct MemoryBuffer<T> : IDisposable where T : unmanaged
	{
		private void* _ptr;
		private int _elementLength;
		private int _byteSize;
		private Allocator _allocator;

		public MemoryBuffer(int count, int alignment, int padding, Allocator allocator)
		{
			var byteSize = (long)sizeof(T) * count + padding;
			_ptr = UnsafeUtility.Malloc(byteSize, alignment, allocator);
			_elementLength = count;
			_byteSize = (int)byteSize;
			_allocator = allocator;
		}
		
		public bool IsValid => _ptr != null;
		
		public T* Ptr => (T*)_ptr;
		
		public int ElementLength => _elementLength;

		public int ByteLength => sizeof(T) * _elementLength;

		public int ByteSize => _byteSize;
		
		public Span<T> AsSpan() => new(_ptr, _elementLength);
		
		public void Dispose()
		{
			UnsafeUtility.Free(_ptr, _allocator);
			
			_ptr = null;
			_byteSize = _elementLength = 0;
			_allocator = default;
		}
	}

	public unsafe struct MemoryBlock : IDisposable
	{
		private void* _ptr;
		private int _length;
		private Allocator _allocator;

		public MemoryBlock(int length, int alignment, Allocator allocator)
		{
			_ptr = UnsafeUtility.Malloc(length, alignment, allocator);
			_length = length;
			_allocator = allocator;
		}

		public void* Ptr => _ptr;
		
		public int Length => _length;
		
		public Span<byte> AsSpan() => new(_ptr, _length);
		
		public void Dispose()
		{
			UnsafeUtility.Free(_ptr, _allocator);

			_ptr = null;
			_length = 0;
			_allocator = default;
		}
	}
}