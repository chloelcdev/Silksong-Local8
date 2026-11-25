using System;

namespace Local8.Silksong.Core;

internal sealed class RescueHold
{
	private bool released = true;

	private double held;

	private double until;

	internal bool Tick(bool pressed, bool eligible, double dt, double now, double hold = 0.35)
	{
		if (!eligible || !PartyMath.Finite(dt) || !PartyMath.Finite(now))
		{
			held = 0.0;
			released = false;
			return false;
		}
		if (!pressed)
		{
			released = true;
			held = 0.0;
			return false;
		}
		if (!released || now < until)
		{
			held = 0.0;
			return false;
		}
		held += PartyMath.Clamp(dt, 0.0, 0.1);
		if (held < PartyMath.Clamp(PartyMath.Finite(hold) ? hold : 0.35, 0.15, 1.0))
		{
			return false;
		}
		held = 0.0;
		released = false;
		return true;
	}

	internal void Cooldown(double now, bool success, double seconds = 25.0)
	{
		if (PartyMath.Finite(now))
		{
			until = now + (success ? PartyMath.Clamp(PartyMath.Finite(seconds) ? seconds : 25.0, 5.0, 60.0) : 3.0);
		}
	}

	internal double Remaining(double now)
	{
		return Math.Max(0.0, until - now);
	}

	internal void Reset(bool requireRelease = false)
	{
		held = 0.0;
		released = !requireRelease;
	}
}
