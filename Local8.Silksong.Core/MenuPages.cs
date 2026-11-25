using System;

namespace Local8.Silksong.Core;

internal static class MenuPages
{
	internal static readonly int[] PersonalOrder = new int[4] { 0, 7, 1, 2 };

	internal static readonly int[] Order = new int[8] { 0, 7, 1, 2, 3, 4, 5, 6 };

	internal static bool Personal(int page)
	{
		if (page != 0 && page != 7 && page != 1)
		{
			return page == 2;
		}
		return true;
	}

	internal static int Next(int page, int direction)
	{
		int num = Array.IndexOf(Order, page);
		if (num < 0)
		{
			return 0;
		}
		return Order[(num + ((direction >= 0) ? 1 : (-1)) + Order.Length) % Order.Length];
	}
}
