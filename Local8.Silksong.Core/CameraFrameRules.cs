using System;

namespace Local8.Silksong.Core;

internal static class CameraFrameRules
{
	internal static double Setting(double value, double fallback, double minimum, double maximum)
	{
		return PartyMath.Clamp(PartyMath.Finite(value) ? value : fallback, minimum, maximum);
	}

	internal static CameraFrameMode Mode(bool enabled, int players, bool roomReady, bool following, bool scripted, bool gameplay, double delta, bool externalOwner = false, bool retainSameRoom = false)
	{
		if ((!enabled || players < 2 || (!roomReady && !retainSameRoom) || !following) | scripted | externalOwner)
		{
			return CameraFrameMode.Yield;
		}
		if (!(roomReady & gameplay) || !PartyMath.Finite(delta) || !(delta > 0.0))
		{
			return CameraFrameMode.Hold;
		}
		return CameraFrameMode.Track;
	}

	internal static double Center(double desired, double low, double high, double half, double native)
	{
		if (!(high - low < 2.0 * half))
		{
			return PartyMath.Center(desired, low, high, half);
		}
		return native;
	}

	internal static double Follow(double from, double to, double delta, double speed)
	{
		if (!PartyMath.Finite(from) || !PartyMath.Finite(to) || !PartyMath.Finite(delta) || !PartyMath.Finite(speed) || speed <= 0.0)
		{
			return from;
		}
		delta = PartyMath.Clamp(delta, 0.0, 0.05);
		double a = (to - from) * (1.0 - Math.Exp((0.0 - delta) / 0.28));
		double num = speed * delta;
		return from + PartyMath.Clamp(a, 0.0 - num, num);
	}
}
