using System;

namespace Local8.Silksong.Core;

internal static class EquipmentBoardLayout
{
	internal const int Width = 1600;

	internal const int Height = 1000;

	internal static MenuBounds Card(int position, int count)
	{
		if (count < 1 || count > 8 || position < 0 || position >= count)
		{
			return default;
		}
		int num = ((count == 1) ? 1 : ((count <= 4) ? 2 : 4));
		int num2 = (count + num - 1) / num;
		double num3 = Math.Min(760.0, (1544.0 - (double)(num - 1) * 12.0) / (double)num);
		double num4 = (790.0 - (double)(num2 - 1) * 12.0) / (double)num2;
		int num5 = position / num;
		int num6 = position % num;
		int num7 = Math.Min(num, count - num5 * num);
		double num8 = (1544.0 - ((double)num7 * num3 + (double)(num7 - 1) * 12.0)) * 0.5;
		return new MenuBounds(28.0 + num8 + (double)num6 * (num3 + 12.0), 118.0 + (double)num5 * (num4 + 12.0), num3, num4);
	}
}
