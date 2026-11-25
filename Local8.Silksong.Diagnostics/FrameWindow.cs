using System;

namespace Local8.Silksong.Diagnostics;

internal sealed class FrameWindow
{
	private readonly float[] samples = new float[600];

	private readonly float[] sorted = new float[600];

	private int index;

	private int count;

	internal void Add(float seconds)
	{
		if (!(seconds <= 0f) && !float.IsNaN(seconds) && !float.IsInfinity(seconds))
		{
			samples[index] = seconds * 1000f;
			index = (index + 1) % samples.Length;
			count = Math.Min(count + 1, samples.Length);
		}
	}

	internal FrameSummary Describe()
	{
		Array.Copy(samples, sorted, count);
		Array.Sort(sorted, 0, count);
		return new FrameSummary(count, (count == 0) ? 0f : sorted[(count - 1) / 2], (count == 0) ? 0f : sorted[(int)Math.Floor((double)(count - 1) * 0.95)], (count == 0) ? 0f : sorted[count - 1]);
	}
}
