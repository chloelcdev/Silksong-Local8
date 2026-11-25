using System;

namespace Local8.Silksong.Core;

internal static class PartyPresence
{
	internal static double Contain(double center, double half, double low, double high, double roomLow, double roomHigh)
	{
		if (!PartyMath.Finite(center) || !PartyMath.Finite(half) || !PartyMath.Finite(low) || !PartyMath.Finite(high) || !PartyMath.Finite(roomLow) || !PartyMath.Finite(roomHigh) || half <= 0.0 || high < low || roomHigh < roomLow)
		{
			return center;
		}
		double num = high - half + 0.02;
		double num2 = low + half - 0.02;
		if (num > num2)
		{
			return (low + high) * 0.5;
		}
		double num3 = roomLow + half;
		double num4 = roomHigh - half;
		if (num3 <= num4)
		{
			double num5 = Math.Max(num, num3);
			double num6 = Math.Min(num2, num4);
			if (num5 <= num6)
			{
				num = num5;
				num2 = num6;
			}
		}
		return PartyMath.Clamp(center, num, num2);
	}

	internal static double Leash(double from, double delta, double low, double high)
	{
		if (!PartyMath.Finite(from) || !PartyMath.Finite(delta) || !PartyMath.Finite(low) || !PartyMath.Finite(high) || low >= high || delta == 0.0)
		{
			return from;
		}
		if (from < low)
		{
			if (!(delta < 0.0))
			{
				return Math.Min(from + delta, high);
			}
			return from;
		}
		if (from > high)
		{
			if (!(delta > 0.0))
			{
				return Math.Max(from + delta, low);
			}
			return from;
		}
		double num = ((delta < 0.0) ? (from - low) : (high - from));
		double num2 = Math.Max(2.0, Math.Min(5.0, (high - low) * 0.22));
		double num3 = PartyMath.Clamp(num / num2, 0.0, 1.0);
		double num4 = 0.03 + 0.97 * num3 * num3;
		return PartyMath.Clamp(from + delta * num4, low, high);
	}

	internal static bool ChangeLeader(double next, double previous, double elapsed)
	{
		if (next > previous + 2.0)
		{
			return elapsed >= 0.8;
		}
		return false;
	}

	internal static int HudColumns(int count)
	{
		return Math.Min(4, Math.Max(1, count));
	}

	internal static int HudRows(int count)
	{
		return (Math.Max(1, count) + HudColumns(count) - 1) / HudColumns(count);
	}
}
