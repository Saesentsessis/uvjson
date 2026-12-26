using System;
using System.Linq;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Validation.Core.Duplicates;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary><see cref="JsonSeenTags"/> on each instruction set, and how well its tags tell values apart.</summary>
	public unsafe class SeenTagsTests
	{
		public enum TagPath
		{
			Dispatch,
			Avx2,
			Sse2,
			Scalar
		}

		// The tag at every place, or nowhere, for every count. Those past the count must not matter, nor must near misses
		[Test]
		public void IsAny_LooksAtTheCountedTagsOnly([Values] TagPath path, [Values(0, 1, 0x7FFF, 0x8000, 0xFFFF)] int tag)
		{
			var tags = stackalloc ushort[JsonSeenTags.WindowTags];
			var state = stackalloc int[3];

			for (var place = 0; place <= JsonSeenTags.WindowTags; place++)
			for (var count = 0; count <= JsonSeenTags.WindowTags; count++)
			{
				for (var i = 0; i < JsonSeenTags.WindowTags; i++)
					tags[i] = (ushort)(i == place ? tag : tag ^ (1 << i));

				state[0] = state[1] = state[2] = 0;
				new CompareJob { Tags = tags, Tag = (ushort)tag, Count = count, Path = path, State = state }.Run();
				Assert.AreEqual(0, state[0], "Ran as managed code: is Burst enabled?");

				if (state[1] == 0)
					Assert.Ignore($"{path} is unavailable on this machine.");

				Assert.AreEqual(place < count, state[2] != 0, $"at {place} of {count}");
				Assert.AreEqual(place < count, JsonSeenTags.IsAny((ushort)tag, tags, count), $"managed, at {place} of {count}");
			}
		}

		// Numbers in a row, multiples of powers of two, and doubles that only differ in their high bits
		[Test]
		public void Tags_TellUsualNumbersApart()
		{
			AssertDistinct("numbers", Enumerable.Range(0, 60000).Select(n => (ulong)n));
			AssertDistinct("multiples of 65536", Enumerable.Range(0, 60000).Select(n => (ulong)n << 16));
			AssertDistinct("multiples of 2^32", Enumerable.Range(0, 60000).Select(n => (ulong)n << 32));
			AssertDistinct("halves", Enumerable.Range(1, 1000).Select(n => (ulong)BitConverter.DoubleToInt64Bits(n / 2.0)));
		}

		private static void AssertDistinct(string name, System.Collections.Generic.IEnumerable<ulong> values)
		{
			var tags = values.Select(JsonSeenTags.Of).ToArray();
			Assert.Greater(tags.Distinct().Count(), tags.Length * 9 / 10, name);
		}

		[BurstCompile(CompileSynchronously = true)]
		private struct CompareJob : IJob
		{
			[NativeDisableUnsafePtrRestriction] public ushort* Tags;
			public ushort Tag;
			public int Count;
			public TagPath Path;

			// [0]: ran managed; [1]: the path is available; [2]: the answer
			[NativeDisableUnsafePtrRestriction] public int* State;

			public void Execute()
			{
				MarkManaged();
				State[1] = 1;

				switch (Path)
				{
					case TagPath.Avx2:
						State[1] = X86.Avx2.IsAvx2Supported ? 1 : 0;
						State[2] = JsonSeenTags.IsAnyAvx2(Tag, Tags, Count) ? 1 : 0;
						break;
					case TagPath.Sse2:
						State[1] = X86.Sse2.IsSse2Supported ? 1 : 0;
						State[2] = JsonSeenTags.IsAnySse2(Tag, Tags, Count) ? 1 : 0;
						break;
					case TagPath.Scalar:
						State[2] = JsonSeenTags.IsAnyScalar(Tag, Tags, Count) ? 1 : 0;
						break;
					default:
						State[2] = JsonSeenTags.IsAny(Tag, Tags, Count) ? 1 : 0;
						break;
				}
			}

			[BurstDiscard]
			private void MarkManaged() => State[0] = 1;
		}
	}
}
