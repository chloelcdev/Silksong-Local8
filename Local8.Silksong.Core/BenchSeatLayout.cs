using System;

namespace Local8.Silksong.Core;

internal sealed class BenchSeatLayout
{
	internal const float EquipmentRadius = 4f;

	internal const float EquipmentHeight = 1.65f;

	internal const float SharedSeatRadius = 3.4f;

	internal const float SharedSeatHeight = 1.25f;

	private readonly int[] occupants = new int[8];

	internal static bool InReach(double dx, double dy, double radius, double height)
	{
		if (PartyMath.Finite(dx) && PartyMath.Finite(dy) && Math.Abs(dy) <= height)
		{
			return dx * dx + dy * dy <= radius * radius;
		}
		return false;
	}

	internal int Reserve(int player, Func<int, bool>? fits = null)
	{
		if (player < 1 || player > 8)
		{
			return -1;
		}
		for (int i = 0; i < 8; i++)
		{
			if (occupants[i] == player)
			{
				return i;
			}
		}
		for (int j = 0; j < 8; j++)
		{
			if (occupants[j] == 0 && (fits == null || fits(j)))
			{
				occupants[j] = player;
				return j;
			}
		}
		return -1;
	}

	internal void Release(int player)
	{
		for (int i = 0; i < 8; i++)
		{
			if (occupants[i] == player)
			{
				occupants[i] = 0;
			}
		}
	}

	internal static double Offset(int seat, double width)
	{
		if (seat < 0 || seat > 7 || !PartyMath.Finite(width) || width <= 0.0)
		{
			return double.NaN;
		}
		return (double)((seat == 0 || (seat >= 3 && seat % 2 != 0)) ? 1 : (-1)) * (0.5 + (double)(seat / 2)) * (width + 0.18);
	}

	internal static double FirstSeatX(double liveX, double centerX, double width)
	{
		double num = Offset(0, width);
		return Math.Max(liveX, Math.Min(liveX + num, centerX + num));
	}

	internal static bool OnBench(int seat)
	{
		if (seat >= 0)
		{
			return seat < 2;
		}
		return false;
	}
}
