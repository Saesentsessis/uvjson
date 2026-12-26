using System;
using System.Text;
using NUnit.Framework;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Random = System.Random;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// <see cref="JsonTextSearch{TUnits}"/> against loops of one unit at a time: with vectors (Burst) and without (managed),
	/// both encodings, from every position of texts of 0 to 70 units, flush against a no-access page on either side.
	/// </summary>
	public unsafe class TextSearchTests
	{
		private struct Results
		{
			public int EndOfText, AfterQuote, AfterWhitespaces, LineEnds, LineStart;
		}

		// Whichever of them a position can be asked for; the others stay -1
		[BurstCompile(CompileSynchronously = true)]
		private struct SearchJob : IJob
		{
			[NativeDisableUnsafePtrRestriction] public byte* Data;
			[NativeDisableUnsafePtrRestriction] public Results* Output;
			public int Length, LastQuote, FirstQuote;
			public bool IsUtf16;

			public void Execute()
			{
				if (IsUtf16)
					Run<Utf16CodeUnits>();
				else
					Run<Utf8CodeUnits>();
			}

			private void Run<TUnits>() where TUnits : unmanaged, ICodeUnits
			{
				for (var i = 0; i <= Length; i++)
				{
					Output[i].EndOfText = i <= LastQuote ? JsonTextSearch<TUnits>.EndOfText(Data, Length, i) : -1;
					Output[i].AfterQuote = i > FirstQuote ? JsonTextSearch<TUnits>.AfterQuoteBefore(Data, i) : -1;
					Output[i].AfterWhitespaces = JsonTextSearch<TUnits>.SkipWhitespaces(Data, Length, i);
					Output[i].LineEnds = JsonTextSearch<TUnits>.CountLineEnds(Data, i, out Output[i].LineStart);
				}
			}
		}

		[OneTimeSetUp]
		public void RequireSupport() => GuardedMemory.RequireSupport();

		private static Results Expected(string text, int i, int lastQuote, int firstQuote)
		{
			var expected = new Results { EndOfText = -1, AfterQuote = -1, AfterWhitespaces = i };

			if (i <= lastQuote)
			{
				expected.EndOfText = i;

				while (text[expected.EndOfText] != '"')
					expected.EndOfText += text[expected.EndOfText] == '\\' ? 2 : 1;
			}

			if (i > firstQuote)
				expected.AfterQuote = text.LastIndexOf('"', i - 1) + 1;

			while (expected.AfterWhitespaces < text.Length && " \t\r\n".IndexOf(text[expected.AfterWhitespaces]) >= 0)
				expected.AfterWhitespaces++;

			foreach (var c in text.Substring(0, i))
				expected.LineEnds += c == '\n' ? 1 : 0;

			expected.LineStart = i == 0 ? 0 : text.LastIndexOf('\n', i - 1) + 1;
			return expected;
		}

		[Test]
		public void EveryPosition_MatchesALoop([Values(false, true)] bool isUtf16, [Values(false, true)] bool burst)
		{
			// Near misses: the same low byte or a bit away, and units that are narrowed to 0x00 and 0xFF
			var characters = isUtf16
				? "\"\\ \t\r\n#!a\u0122\u0120\u010A\u8022\u0B0D\u2020\u00A2\u008A\u0000\uFFFF"
				: "\"\\ \t\r\n#!a\u0000\u000B\u007F";
			var random = new Random(isUtf16 ? 5 : 6);
			using var memory = new GuardedMemory(4096);
			var actual = new Results[71];

			for (var n = 0; n < (burst ? 6000 : 1500); n++)
			{
				var text = new StringBuilder();
				var length = random.Next(71);
				var usual = characters[random.Next(characters.Length)];

				// Long runs of one character, so that the searches get far
				while (text.Length < length)
					text.Append(random.Next(n % 3 == 0 ? 2 : 12) == 0 ? characters[random.Next(characters.Length)] : usual);

				// Valid from every position up to the last quote: nothing escapes it
				if (length > 1 && random.Next(4) != 0)
				{
					var quote = random.Next(4) == 0 ? random.Next(1, length) : length - 1;
					text[quote] = '"';
					text[quote - 1] = 'a';
				}

				var json = text.ToString();
				var firstQuote = json.IndexOf('"') < 0 ? int.MaxValue : json.IndexOf('"');
				var lastQuote = json.LastIndexOf('"');

				if (lastQuote > 0 && json[lastQuote - 1] == '\\')
					lastQuote = -1;

				var bytes = Encoding.UTF8.GetBytes(json);

				foreach (var atEnd in new[] { true, false })
				{
					fixed (Results* output = actual)
					{
						var job = new SearchJob
						{
							Data = isUtf16
								? (byte*)(atEnd ? memory.PlaceAtEnd(json) : memory.PlaceAtStart(json))
								: atEnd ? memory.PlaceAtEnd(bytes) : memory.PlaceAtStart(bytes),
							Output = output, Length = length, LastQuote = lastQuote, FirstQuote = firstQuote, IsUtf16 = isUtf16
						};

						if (burst)
							job.Run();
						else
							job.Execute();
					}

					for (var i = 0; i <= length; i++)
					{
						if (actual[i].Equals(Expected(json, i, lastQuote, firstQuote)) == false)
							Assert.Fail($"At {i} of {Uri.EscapeDataString(json.Replace('\uFFFF', '?').Replace('\u8022', '?'))}, atEnd {atEnd}");
					}
				}
			}
		}
	}
}
