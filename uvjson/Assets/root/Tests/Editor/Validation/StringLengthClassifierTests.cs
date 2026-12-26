using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// <see cref="StringLengthClassifier"/> on each instruction set (Burst) against a unit-by-unit reference, for every
	/// unit value and for random windows of the units that matter and their near misses.
	/// </summary>
	public unsafe class StringLengthClassifierTests
	{
		public enum ClassifierPath
		{
			Dispatch,
			Avx2,
			Sse2
		}

		private const int Window = StringLengthClassifier.WindowUnits;

		[Test]
		public void Masks_MatchReference([Values] ClassifierPath path, [Values(false, true)] bool utf16,
			[Values(false, true)] bool inCodePoints)
		{
			var windows = Windows(utf16);
			var units = windows.SelectMany(window => window).ToArray();
			var bytes = units.Select(unit => (byte)unit).ToArray();
			var masks = new JsonLengthMasks[windows.Count];
			var state = new int[2];

			fixed (ushort* unitsPtr = units)
			fixed (byte* bytesPtr = bytes)
			fixed (JsonLengthMasks* masksPtr = masks)
			fixed (int* statePtr = state)
			{
				new ClassifyJob
				{
					Units = utf16 ? unitsPtr : null,
					Bytes = bytesPtr,
					Count = windows.Count,
					InCodePoints = inCodePoints,
					Path = path,
					Masks = masksPtr,
					State = statePtr
				}.Run();
			}

			Assert.AreEqual(0, state[0], "Ran as managed code: is Burst enabled?");

			if (state[1] == 0)
				Assert.Ignore($"{path} is unavailable on this machine.");

			for (var w = 0; w < windows.Count; w++)
			{
				var window = windows[w];
				var context = string.Join(" ", window.Select(unit => unit.ToString("X")));

				Assert.AreEqual(Mask(window, unit => unit == '\\'), masks[w].Backslash, context);
				Assert.AreEqual(Mask(window, unit => unit == 'u'), masks[w].LetterU, context);

				if (utf16)
				{
					Assert.AreEqual(inCodePoints ? Mask(window, unit => unit >= 0xDC00 && unit <= 0xDFFF) : 0u,
						masks[w].Uncounted, context);
					Assert.AreEqual(0u, masks[w].Supplementary, context);
				}
				else
				{
					Assert.AreEqual(Mask(window, unit => unit >= 0x80 && unit <= 0xBF), masks[w].Uncounted, context);
					Assert.AreEqual(Mask(window, unit => unit >= 0xF0), masks[w].Supplementary, context);
				}
			}
		}

		private static uint Mask(ushort[] window, System.Func<ushort, bool> isSet)
		{
			var mask = 0u;

			for (var i = 0; i < Window; i++)
				mask |= isSet(window[i]) ? 1u << i : 0u;

			return mask;
		}

		private static List<ushort[]> Windows(bool utf16)
		{
			var random = new System.Random(20261225);
			var windows = new List<ushort[]>();

			// Every unit value, each at some lane, and the bytes at every lane
			var limit = utf16 ? 65536 : 256 * Window;

			for (var value = 0; value < limit; value++)
			{
				var window = Enumerable.Repeat((ushort)'a', Window).ToArray();
				window[utf16 ? value % Window : value / 256] = (ushort)(utf16 ? value : value % 256);
				windows.Add(window);
			}

			var alphabet = utf16
				? new ushort[] { 0x5C, 0x75, 0x61, 0x15C, 0x5C00, 0x175, 0x805C, 0xD800, 0xDBFF, 0xDC00, 0xDFFF, 0xE000, 0xFFFF }
				: new ushort[] { 0x5C, 0x75, 0x61, 0x7F, 0x80, 0xBF, 0xC0, 0xEF, 0xF0, 0xF4, 0xFF, 0x00, 0xDC, 0xF5 };

			for (var i = 0; i < 2000; i++)
				windows.Add(Enumerable.Range(0, Window).Select(_ => alphabet[random.Next(alphabet.Length)]).ToArray());

			return windows;
		}

		[BurstCompile(CompileSynchronously = true)]
		private struct ClassifyJob : IJob
		{
			// Null for UTF-8
			[NativeDisableUnsafePtrRestriction] public ushort* Units;
			[NativeDisableUnsafePtrRestriction] public byte* Bytes;
			public int Count;
			public bool InCodePoints;
			public ClassifierPath Path;
			[NativeDisableUnsafePtrRestriction] public JsonLengthMasks* Masks;

			// [0]: ran managed; [1]: the path is available
			[NativeDisableUnsafePtrRestriction] public int* State;

			public void Execute()
			{
				MarkManaged();
				State[1] = 1;

				for (var w = 0; w < Count; w++)
				{
					var isAvailable = Units == null
						? Classify(Bytes + w * Window, out Masks[w])
						: Classify(Units + w * Window, out Masks[w]);

					if (isAvailable == false)
						State[1] = 0;
				}
			}

			private bool Classify(byte* units, out JsonLengthMasks masks)
			{
				switch (Path)
				{
					case ClassifierPath.Avx2:
						return StringLengthClassifier.Utf8Avx2(units, out masks);
					case ClassifierPath.Sse2:
						return StringLengthClassifier.Utf8Sse2(units, out masks);
					default:
						StringLengthClassifier.Utf8(units, out masks);
						return true;
				}
			}

			private bool Classify(ushort* units, out JsonLengthMasks masks)
			{
				switch (Path)
				{
					case ClassifierPath.Avx2:
						return StringLengthClassifier.Utf16Avx2(units, InCodePoints, out masks);
					case ClassifierPath.Sse2:
						return StringLengthClassifier.Utf16Sse2(units, InCodePoints, out masks);
					default:
						StringLengthClassifier.Utf16(units, InCodePoints, out masks);
						return true;
				}
			}

			[BurstDiscard]
			private void MarkManaged() => State[0] = 1;
		}
	}
}
