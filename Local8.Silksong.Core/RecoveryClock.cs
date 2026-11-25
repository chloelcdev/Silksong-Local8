using System;

namespace Local8.Silksong.Core;

internal sealed class RecoveryClock
{
	private double retry;

	private bool active;

	internal double Remaining { get; private set; }

	internal bool Seeking { get; private set; }

	internal void Start(double seconds)
	{
		Remaining = (PartyMath.Finite(seconds) ? PartyMath.Clamp(seconds, 0.0, 60.0) : 2.0);
		Seeking = false;
		retry = 0.0;
		active = true;
	}

	internal bool Tick(double delta, bool advancing)
	{
		if (!active || !advancing || !PartyMath.Finite(delta) || delta <= 0.0)
		{
			return false;
		}
		delta = PartyMath.Clamp(delta, 0.0, 0.1);
		Remaining = Math.Max(0.0, Remaining - delta);
		if (Remaining > 1E-06)
		{
			return false;
		}
		Remaining = 0.0;
		Seeking = true;
		retry = Math.Max(0.0, retry - delta);
		if (retry > 1E-06)
		{
			return false;
		}
		retry = 0.2;
		return true;
	}

	internal void Retry()
	{
		if (active && Seeking)
		{
			retry = 0.0;
		}
	}

	internal void Reset()
	{
		active = false;
		Remaining = (retry = 0.0);
		Seeking = false;
	}
}
