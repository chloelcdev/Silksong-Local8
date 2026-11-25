using System;

namespace Local8.Silksong.Core;

internal static class LandingSpace
{
	internal static int NearestFloor(float[] heights, int count, double feet)
	{
		if (heights == null || count < 0 || count > heights.Length || !PartyMath.Finite(feet))
		{
			return -1;
		}
		int num = -1;
		double num2 = double.PositiveInfinity;
		for (int i = 0; i < count; i++)
		{
			if (PartyMath.Finite(heights[i]))
			{
				double num3 = Math.Abs((double)heights[i] - feet);
				if (num3 < num2 || (num3 == num2 && (num < 0 || heights[i] > heights[num])))
				{
					num = i;
					num2 = num3;
				}
			}
		}
		return num;
	}

	internal static bool Overlaps(double ax, double ay, double aw, double ah, double bx, double by, double bw, double bh, double padding = 0.04)
	{
		if (!PartyMath.Finite(ax) || !PartyMath.Finite(ay) || !PartyMath.Finite(aw) || !PartyMath.Finite(ah) || !PartyMath.Finite(bx) || !PartyMath.Finite(by) || !PartyMath.Finite(bw) || !PartyMath.Finite(bh) || !PartyMath.Finite(padding) || aw <= 0.0 || ah <= 0.0 || bw <= 0.0 || bh <= 0.0 || padding < 0.0)
		{
			return true;
		}
		if (Math.Abs(ax - bx) < (aw + bw) * 0.5 + padding)
		{
			return Math.Abs(ay - by) < (ah + bh) * 0.5 + padding;
		}
		return false;
	}
}
