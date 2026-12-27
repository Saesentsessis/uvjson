using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>
/// Times every <see cref="IBenchVariant"/> in the player over Resources/bench.bytes, on the phone's fastest core and on
/// a slow one. The variants take turns inside each round, so heat and clock changes hit all of them alike. Log lines:
/// "NEONBENCH row core|input|kind|variant|best MB/s|median MB/s|best ns per document" (MB of input bytes).
/// </summary>
public static unsafe class NeonBench
{
	private const int Rounds = 7;
	private const double SampleSeconds = 0.012;

	private static readonly string[] Kinds = { "structural8", "structural16", "schema8", "schema16", "compile" };

	[DllImport("c", EntryPoint = "sched_setaffinity")]
	private static extern int SetAffinity(int thread, IntPtr size, ref ulong mask);

	public static void Run()
	{
		var variants = new List<(string Name, IBenchVariant Variant)>();

		foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
		{
			if (assembly.GetName().Name.EndsWith(".Json.Schema.Runtime") == false)
				continue;

			foreach (var type in assembly.GetTypes())
				if (typeof(IBenchVariant).IsAssignableFrom(type) && type.IsClass)
					variants.Add((type.Namespace.Split('.')[0], (IBenchVariant)Activator.CreateInstance(type)));
		}

		variants.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));

		var (fast, slow) = FindCores();
		using var reader = new BinaryReader(new MemoryStream(Resources.Load<TextAsset>("bench").bytes));
		var inputs = new List<(string Name, string Schema, byte[] Utf8)>();

		for (var i = reader.ReadInt32(); i > 0; i--)
			inputs.Add((Text(reader), Text(reader), reader.ReadBytes(reader.ReadInt32())));

		// In the Editor (NeonCheckBuild.BenchInEditor): one pass, on whatever core it gets
		var cores = Application.isEditor ? new[] { ("editor", 0) } : new[] { ("fast", fast), ("slow", slow) };

		foreach (var (name, core) in cores)
		{
			var pinned = Pin(1ul << core);
			Debug.Log($"NEONBENCH core {name}: cpu{core}, pinned {pinned}, {variants.Count} variants, {SystemInfo.deviceModel}");

			foreach (var input in inputs)
				Time(name, input.Name, input.Schema, input.Utf8, variants);
		}

		Pin(ulong.MaxValue);
		Debug.Log("NEONBENCH done");
	}

	private static bool Pin(ulong mask) => Application.isEditor == false && SetAffinity(0, (IntPtr)8, ref mask) == 0;

	private static void Time(string core, string name, string schema, byte[] utf8,
		List<(string Name, IBenchVariant Variant)> variants)
	{
		var utf16 = Encoding.Unicode.GetBytes(Encoding.UTF8.GetString(utf8));
		var samples = new double[Rounds];

		// An input without a schema is one itself, and gets compiled
		var isSchema = schema.Length == 0;

		for (var kind = isSchema ? 4 : 0; kind < (isSchema ? 5 : 4); kind++)
		{
			var bytes = (kind & 1) == 0 ? utf8 : utf16;
			var units = (kind & 1) == 0 ? bytes.Length : bytes.Length / 2;

			fixed (byte* data = bytes)
			{
				// An older version may not know what the schema asks for
				var all = variants;
				variants = new List<(string Name, IBenchVariant Variant)>();

				foreach (var variant in all)
					if (Accepts(variant.Variant, kind, data, units, schema))
						variants.Add(variant);
					else
						Debug.Log($"NEONBENCH without {variant.Name}: {name}");

				var counts = new int[variants.Count];
				var times = new double[variants.Count, Rounds];

				for (var v = 0; v < variants.Count; v++)
				{
					// Warm-up, and how many documents a sample takes
					var once = Math.Max(Seconds(variants[v].Variant, kind, data, units, schema, 1, name), 1e-7);
					var some = Math.Max(1, (int)(SampleSeconds / 4 / once));
					var each = Seconds(variants[v].Variant, kind, data, units, schema, some, name) / some;
					counts[v] = Math.Max(1, (int)(SampleSeconds / each));
				}

				for (var round = 0; round < Rounds; round++)
				for (var v = 0; v < variants.Count; v++)
					times[v, round] = Seconds(variants[v].Variant, kind, data, units, schema, counts[v], name) / counts[v];

				for (var v = 0; v < variants.Count; v++)
				{
					for (var round = 0; round < Rounds; round++)
						samples[round] = times[v, round];

					Array.Sort(samples);
					Debug.Log($"NEONBENCH row {core}|{name}|{Kinds[kind]}|{variants[v].Name}|" +
					          $"{(bytes.Length / samples[0] / 1e6).ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}|" +
					          $"{(bytes.Length / samples[Rounds / 2] / 1e6).ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}|" +
					          $"{(samples[0] * 1e9).ToString("F0", System.Globalization.CultureInfo.InvariantCulture)}");
				}
			}
		}
	}

	private static bool Accepts(IBenchVariant variant, int kind, byte* data, int units, string schema)
	{
		try
		{
			return variant.Run(kind, data, units, schema, 1);
		}
		catch (System.IO.InvalidDataException)
		{
			return false;
		}
	}

	private static double Seconds(IBenchVariant variant, int kind, byte* data, int units, string schema, int count, string name)
	{
		var started = Stopwatch.GetTimestamp();
		var valid = variant.Run(kind, data, units, schema, count);
		var elapsed = Stopwatch.GetTimestamp() - started;

		if (valid == false)
			throw new InvalidOperationException($"{name} isn't valid for {variant.GetType().FullName}, {Kinds[kind]}");

		return elapsed / (double)Stopwatch.Frequency;
	}

	// The cores with the highest and the lowest maximum clock
	private static (int Fast, int Slow) FindCores()
	{
		int fast = 0, slow = 0;
		long highest = -1, lowest = long.MaxValue;

		for (var core = 0; core < SystemInfo.processorCount; core++)
		{
			long clock;

			try
			{
				clock = long.Parse(File.ReadAllText($"/sys/devices/system/cpu/cpu{core}/cpufreq/cpuinfo_max_freq").Trim());
			}
			catch (Exception)
			{
				continue;
			}

			Debug.Log($"NEONBENCH cpu{core}: {clock / 1000} MHz");

			if (clock > highest)
				(highest, fast) = (clock, core);

			if (clock < lowest)
				(lowest, slow) = (clock, core);
		}

		return (fast, slow);
	}

	private static string Text(BinaryReader reader) => Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadInt32()));
}
