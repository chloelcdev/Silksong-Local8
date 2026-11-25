using System;

namespace Local8.Silksong.Core;

internal sealed class SilkHudPulse
{
	private const float Duration = 0.48f;

	private readonly float[] until = new float[18];

	private long generation;

	private int value;

	private int capacity;

	private bool initialized;

	internal void Reset()
	{
		initialized = false;
		Array.Clear(until, 0, until.Length);
	}

	internal void Observe(long actor, int current, int maximum, float now)
	{
		if (!initialized || actor != generation || capacity != maximum)
		{
			Array.Clear(until, 0, until.Length);
			generation = actor;
			capacity = maximum;
			value = current;
			initialized = true;
		}
		else if (value != current)
		{
			int num = Math.Max(1, Math.Min(until.Length, maximum));
			double val = HudLayout.Ratio(value, maximum) * (double)num;
			double val2 = HudLayout.Ratio(current, maximum) * (double)num;
			int num2 = (int)Math.Floor(Math.Min(val, val2));
			int num3 = (int)Math.Ceiling(Math.Max(val, val2));
			for (int i = num2; i < num3; i++)
			{
				until[i] = now + 0.48f;
			}
			value = current;
		}
	}

	internal float Brightness(int segment, float now)
	{
		float num = (float)PartyMath.Clamp((until[segment] - now) / 0.48f, 0.0, 1.0);
		return num * num * (3f - 2f * num);
	}
}
