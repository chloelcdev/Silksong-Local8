using System;

namespace Local8.Silksong.Core;

internal static class PartyMath
{
	internal static bool Finite(double a)
	{
		if (!double.IsNaN(a))
		{
			return !double.IsInfinity(a);
		}
		return false;
	}

	internal static double Clamp(double a, double lo, double hi)
	{
		return Math.Max(lo, Math.Min(hi, a));
	}

	internal static double Center(double a, double lo, double hi, double half)
	{
		if (!(hi - lo < 2.0 * half))
		{
			return Clamp(a, lo + half, hi - half);
		}
		return (hi + lo) * 0.5;
	}

	internal static double HalfHeight(double minX, double maxX, double minY, double maxY, double aspect, double normal, double limit, double roomW, double roomH, double marginX = 2.8, double marginY = 2.1)
	{
		if (!Finite(minX) || !Finite(maxX) || !Finite(minY) || !Finite(maxY) || !Finite(aspect) || !Finite(normal) || !Finite(limit) || !Finite(roomW) || !Finite(roomH) || !Finite(marginX) || !Finite(marginY) || marginX < 0.0 || marginY < 0.0 || maxX < minX || maxY < minY || normal <= 0.0 || roomW <= 0.0 || roomH <= 0.0)
		{
			return normal;
		}
		aspect = Math.Max(0.1, aspect);
		double a = Math.Max((maxY - minY) * 0.5 + marginY, ((maxX - minX) * 0.5 + marginX) / aspect);
		double hi = Math.Max(normal, Math.Min(normal * Math.Max(1.0, limit), Math.Min(roomH * 0.5, roomW * 0.5 / aspect)));
		return Clamp(a, normal, hi);
	}

	internal static double LandingHeight(double ground, double height, double offset)
	{
		if (!Finite(ground) || !Finite(height) || !Finite(offset) || !(height > 0.0))
		{
			return double.NaN;
		}
		return ground + height * 0.5 - offset + 0.06;
	}

	internal static double ArrivalTime(double distance)
	{
		return Clamp(distance / 55.0, 0.12, 0.45);
	}

	internal static double ArrivalProgress(double elapsed, double duration)
	{
		double num = Clamp(elapsed / Math.Max(0.001, duration), 0.0, 1.0);
		return num * num * (3.0 - 2.0 * num);
	}
}
