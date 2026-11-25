using System;
using System.Collections.Generic;

namespace Local8.Silksong.Core;

internal sealed class TraceBuffer
{
	private readonly Queue<TraceEntry> entries = new Queue<TraceEntry>();

	private readonly int capacity;

	private readonly int budget;

	private int chars;

	private long sequence;

	private double time;

	internal long Dropped { get; private set; }

	internal long LastSequence => sequence;

	internal int Count => entries.Count;

	internal int Characters => chars;

	internal TraceBuffer(int capacity = 8192, int characterBudget = 2097152)
	{
		if (capacity < 1 || characterBudget < 128)
		{
			throw new ArgumentOutOfRangeException();
		}
		this.capacity = capacity;
		budget = characterBudget;
	}

	internal static string Bounded(string? text, int limit)
	{
		if (string.IsNullOrEmpty(text))
		{
			return "";
		}
		int num = Math.Min(text.Length, limit);
		if (num > 0 && char.IsHighSurrogate(text[num - 1]))
		{
			num--;
		}
		char[] array = text.Substring(0, num).ToCharArray();
		for (int i = 0; i < array.Length; i++)
		{
			if (char.IsControl(array[i]))
			{
				array[i] = ' ';
			}
		}
		return new string(array);
	}

	internal TraceEntry Add(double seconds, int player, string kind, string detail)
	{
		if (!double.IsNaN(seconds) && !double.IsInfinity(seconds))
		{
			time = Math.Max(time, Math.Max(0.0, seconds));
		}
		TraceEntry traceEntry = new TraceEntry(++sequence, time, (player >= 1 && player <= 8) ? player : 0, Bounded(kind, 32), Bounded(detail, Math.Min(768, budget - 112)));
		while (entries.Count > 0 && (entries.Count >= capacity || chars + traceEntry.Cost > budget))
		{
			chars -= entries.Dequeue().Cost;
			Dropped++;
		}
		entries.Enqueue(traceEntry);
		chars += traceEntry.Cost;
		return traceEntry;
	}

	internal TraceEntry[] Snapshot()
	{
		return entries.ToArray();
	}

	internal TraceEntry[] After(long after, int maximum)
	{
		List<TraceEntry> list = new List<TraceEntry>();
		if (maximum <= 0)
		{
			return list.ToArray();
		}
		foreach (TraceEntry entry in entries)
		{
			if (entry.Sequence > after)
			{
				list.Add(entry);
				if (list.Count == maximum)
				{
					break;
				}
			}
		}
		return list.ToArray();
	}

	internal void Clear()
	{
		Dropped += entries.Count;
		entries.Clear();
		chars = 0;
	}
}
