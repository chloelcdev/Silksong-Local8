using System;

namespace Local8.Silksong.Core;

internal static class RescueClothSound
{
	internal const int Rate = 24000;

	internal const int Length = 11520;

	internal static float[] Samples()
	{
		float[] array = new float[11520];
		uint num = 2351015733u;
		double num2 = 0.0;
		double num3 = 0.0;
		for (int i = 0; i < array.Length; i++)
		{
			num ^= num << 13;
			num ^= num >> 17;
			num ^= num << 5;
			double num4 = (double)(num & 0xFFFFFF) / 8388607.5 - 1.0;
			num2 += 0.28 * (num4 - num2);
			num3 += 0.035 * (num2 - num3);
			double num5 = (double)i / 24000.0;
			double num6 = Math.Min(1.0, num5 / 0.025) * Math.Min(1.0, (double)(11519 - i) / 1560.0);
			double num7 = 0.58 + 0.42 * Math.Pow(Math.Sin(Math.PI * num5 / 0.095), 2.0);
			array[i] = (float)((1.1 * (num2 - num3) + 0.1 * (num4 - num2)) * num6 * num7 * 0.62);
		}
		return array;
	}
}
