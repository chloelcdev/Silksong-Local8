using System;

namespace Local8.Silksong.Core;

internal static class CloakPixel
{
	internal static byte RedWeight(byte red, byte green, byte blue, byte alpha)
	{
		if (alpha < 16 || red < 34)
		{
			return 0;
		}
		int num = red - Math.Max(green, blue);
		if (num < 10 || num * 5 < red || Math.Abs(green - blue) * 2 > num + 8)
		{
			return 0;
		}
		return (byte)Math.Min(255, (num - 9) * 18);
	}
}
