using System;

namespace Local8.Silksong.Core;

internal static class EdgeArrow
{
	internal static double Angle(double x, double y)
	{
		if (PartyMath.Finite(x) && PartyMath.Finite(y) && !(x * x + y * y < 1E-12))
		{
			return Math.Atan2(y, x) * 180.0 / Math.PI + 90.0;
		}
		return 0.0;
	}

	internal static bool Pixel(int x, int y)
	{
		if (y >= 2 && y <= 13)
		{
			return Math.Abs((double)x - 7.5) <= (double)(y - 2) * 0.48;
		}
		return false;
	}
}
