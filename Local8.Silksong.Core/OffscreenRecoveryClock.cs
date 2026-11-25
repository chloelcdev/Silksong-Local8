using System;

namespace Local8.Silksong.Core;

internal struct OffscreenRecoveryClock
{
	private ActorHandle actor;

	private double elapsed;

	private double retry;

	internal int? WarningSeconds(ActorHandle current, double delay)
	{
		double num = delay - elapsed;
		if (actor != current || elapsed <= 0.0 || !PartyMath.Finite(delay) || delay <= 0.0 || num > 5.000001)
		{
			return null;
		}
		return (int)Math.Ceiling(Math.Max(0.0, num - 1E-06));
	}

	internal bool Tick(ActorHandle current, double delta, double delay)
	{
		if (actor != current)
		{
			Reset();
			actor = current;
		}
		if (!PartyMath.Finite(delta) || delta <= 0.0 || !PartyMath.Finite(delay) || delay <= 0.0)
		{
			return false;
		}
		double num = Math.Min(0.1, delta);
		elapsed = Math.Min(60.0, elapsed + num);
		retry = Math.Max(0.0, retry - num);
		if (elapsed + 1E-06 < delay || retry > 1E-06)
		{
			return false;
		}
		retry = 0.2;
		return true;
	}

	internal void Reset()
	{
		this = default;
	}
}
