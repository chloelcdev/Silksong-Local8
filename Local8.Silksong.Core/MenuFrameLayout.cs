using System;

namespace Local8.Silksong.Core;

internal static class MenuFrameLayout
{
	internal static double Corner(double width, double height, double limit = 21.0)
	{
		if (!(width > 0.0) || !(height > 0.0))
		{
			return 0.0;
		}
		return Math.Min(limit, Math.Min(height * 0.42, width * 0.25));
	}

	internal static double Inset(double corner)
	{
		return corner * 5.5 / 63.0;
	}

	internal static double Stroke(double corner)
	{
		return corner * 3.0 / 63.0;
	}

	internal static double ThreadAlpha(int x, int width)
	{
		if (width < 2 || x < 0 || x >= width)
		{
			return 0.0;
		}
		double num = Math.Min(12.0, (double)(width - 1) * 0.5);
		double num2 = Math.Min(1.0, (double)Math.Min(x, width - 1 - x) / num);
		return num2 * num2 * (3.0 - 2.0 * num2);
	}

	internal static byte[] Mask(int width, int height, int corner, float[] art)
	{
		if (width < 2 || height < 2 || corner < 1 || 2 * corner > Math.Min(width, height) || art.Length != 4096)
		{
			throw new ArgumentOutOfRangeException();
		}
		byte[] result = new byte[checked(width * height)];
		double center = Inset(corner);
		double stroke = Stroke(corner);
		for (int i = 0; i < corner; i++)
		{
			for (int j = 0; j < corner; j++)
			{
				double a = Sample(0.5 + ((double)j + 0.5) * 63.0 / (double)corner, 0.5 + ((double)i + 0.5) * 63.0 / (double)corner);
				Put(j, i, a);
				Put(width - 1 - j, i, a);
				Put(j, height - 1 - i, a);
				Put(width - 1 - j, height - 1 - i, a);
			}
		}
		for (int k = Math.Max(0, corner - 2); k < Math.Min(width, width - corner + 2); k++)
		{
			for (int l = 0; l < corner; l++)
			{
				double a2 = Coverage(l, center);
				Put(k, l, a2);
				Put(k, height - 1 - l, a2);
			}
		}
		for (int m = Math.Max(0, corner - 2); m < Math.Min(height, height - corner + 2); m++)
		{
			for (int n = 0; n < corner; n++)
			{
				double a3 = Coverage(n, center);
				Put(n, m, a3);
				Put(width - 1 - n, m, a3);
			}
		}
		return result;
		double Coverage(int pixel, double num)
		{
			return Math.Max(0.0, Math.Min(pixel + 1, num + stroke * 0.5) - Math.Max(pixel, num - stroke * 0.5));
		}
		void Put(int x, int y, double val)
		{
			int num = y * width + x;
			byte b = (byte)Math.Round(255.0 * Math.Max(0.0, Math.Min(1.0, val)));
			if (b > result[num])
			{
				result[num] = b;
			}
		}
		double Sample(double x, double y)
		{
			x = Math.Max(0.0, Math.Min(63.0, x));
			y = Math.Max(0.0, Math.Min(63.0, y));
			int num = (int)x;
			int num2 = (int)y;
			int num3 = Math.Min(63, num + 1);
			int num4 = Math.Min(63, num2 + 1);
			double num5 = x - (double)num;
			double num6 = y - (double)num2;
			return ((double)art[num2 * 64 + num] * (1.0 - num5) + (double)art[num2 * 64 + num3] * num5) * (1.0 - num6) + ((double)art[num4 * 64 + num] * (1.0 - num5) + (double)art[num4 * 64 + num3] * num5) * num6;
		}
	}
}
