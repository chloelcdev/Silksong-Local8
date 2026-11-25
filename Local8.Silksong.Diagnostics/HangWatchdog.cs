using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using HutongGames.PlayMaker;

namespace Local8.Silksong.Diagnostics;

// The "crashes" seen in co-op are Windows app hangs: the main thread stops and never returns, so
// nothing reaches the logs. This background thread notices when Plugin.Update has not run for a
// while and writes the last hooked calls the main thread made (a breadcrumb ring filled by the
// mod's Harmony prefixes) to BepInEx/Local8-Reports/Local8-hang-*.txt, pointing at the loop.
internal static class HangWatchdog
{
	private struct Crumb
	{
		internal MethodBase? Method;

		internal string? Fsm;

		internal string? State;

		internal long Ticks;
	}

	private const int Size = 512;

	private static readonly Crumb[] ring = new Crumb[Size];

	private static int next;

	private static long lastBeat;

	private static long frames;

	private static string scene = "";

	private static string context = "";

	private static string directory = "";

	private static Thread? thread;

	private static long reportedBeat = -1;

	private static volatile bool suspended;

	// Unfocused/paused windows stop the player loop without being a hang.
	internal static void Suspend(bool value)
	{
		Interlocked.Exchange(ref lastBeat, Stopwatch.GetTimestamp());
		suspended = value;
	}

	internal static void Start(string reports)
	{
		if (thread != null)
		{
			return;
		}
		directory = reports;
		Interlocked.Exchange(ref lastBeat, Stopwatch.GetTimestamp());
		thread = new Thread(Run)
		{
			IsBackground = true,
			Name = "Local8 hang watchdog",
			Priority = ThreadPriority.BelowNormal
		};
		thread.Start();
	}

	internal static void Beat(string? sceneName, string? contextState)
	{
		frames++;
		scene = sceneName ?? "";
		if (contextState != null)
		{
			context = contextState;
		}
		Interlocked.Exchange(ref lastBeat, Stopwatch.GetTimestamp());
	}

	internal static void Mark(MethodBase? method, object? instance)
	{
		int i = next;
		next = (i + 1) & (Size - 1);
		ref Crumb c = ref ring[i];
		c.Method = method;
		c.Ticks = Stopwatch.GetTimestamp();
		if (instance is Fsm fsm)
		{
			c.Fsm = fsm.Name;
			c.State = fsm.ActiveStateName;
		}
		else
		{
			c.Fsm = null;
			c.State = null;
		}
	}

	private static void Run()
	{
		while (true)
		{
			try
			{
				Thread.Sleep(1000);
				if (suspended)
				{
					continue;
				}
				long beat = Interlocked.Read(ref lastBeat);
				double stalled = (double)(Stopwatch.GetTimestamp() - beat) / Stopwatch.Frequency;
				if (stalled >= 10.0 && beat != reportedBeat)
				{
					reportedBeat = beat;
					Write(stalled);
				}
			}
			catch
			{
			}
		}
	}

	private static void Write(double stalled)
	{
		StringBuilder sb = new StringBuilder();
		sb.AppendLine("Local8 hang report " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
		sb.AppendLine("Main thread stalled for " + stalled.ToString("0.0") + " s after " + frames + " frames.");
		sb.AppendLine("Scene: " + scene);
		sb.AppendLine("Context: " + context);
		sb.AppendLine();
		Crumb[] copy = (Crumb[])ring.Clone();
		int start = next;
		Dictionary<string, int> counts = new Dictionary<string, int>();
		List<string> recent = new List<string>();
		long now = Stopwatch.GetTimestamp();
		for (int k = 0; k < Size; k++)
		{
			Crumb c = copy[(start + k) & (Size - 1)];
			if (c.Method == null)
			{
				continue;
			}
			string text = (c.Method.DeclaringType?.FullName ?? "?") + "." + c.Method.Name + ((c.Fsm != null) ? (" [fsm " + c.Fsm + " / " + c.State + "]") : "");
			counts[text] = (counts.TryGetValue(text, out int n) ? n : 0) + 1;
			recent.Add("-" + ((double)(now - c.Ticks) / Stopwatch.Frequency).ToString("0.000") + "s  " + text);
		}
		sb.AppendLine("Most frequent of the last " + recent.Count + " hooked calls (a loop shows up here):");
		List<KeyValuePair<string, int>> sorted = new List<KeyValuePair<string, int>>(counts);
		sorted.Sort((a, b) => b.Value.CompareTo(a.Value));
		for (int i = 0; i < Math.Min(25, sorted.Count); i++)
		{
			sb.AppendLine("  " + sorted[i].Value.ToString().PadLeft(4) + "  " + sorted[i].Key);
		}
		sb.AppendLine();
		sb.AppendLine("Last hooked calls, oldest first (time before the report):");
		foreach (string line in recent)
		{
			sb.AppendLine("  " + line);
		}
		Directory.CreateDirectory(directory);
		File.WriteAllText(Path.Combine(directory, "Local8-hang-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt"), sb.ToString());
	}
}
