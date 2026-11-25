using System;

namespace Local8.Silksong.Core;

internal readonly struct ClothColor
{
	internal readonly float Hue;

	internal readonly float Saturation;

	internal readonly float Value;

	internal ClothColor(float red, float green, float blue)
	{
		double num = Channel(red);
		double num2 = Channel(green);
		double num3 = Channel(blue);
		double num4 = Math.Max(num, Math.Max(num2, num3));
		double num5 = Math.Min(num, Math.Min(num2, num3));
		double num6 = num4 - num5;
		double num7 = 0.0;
		if (num6 > 1E-08)
		{
			num7 = ((num4 == num) ? ((num2 - num3) / num6) : ((num4 == num2) ? (2.0 + (num3 - num) / num6) : (4.0 + (num - num2) / num6)));
			num7 /= 6.0;
			if (num7 < 0.0)
			{
				num7++;
			}
		}
		Hue = (float)num7;
		Saturation = (float)Math.Min(2.0, (num4 <= 1E-08) ? 0.0 : (num6 / num4 / 0.78));
		Value = (float)num4;
	}

	private static double Channel(float value)
	{
		if (!float.IsNaN(value) && !float.IsInfinity(value))
		{
			return PartyMath.Clamp(value, 0.0, 1.0);
		}
		return 0.0;
	}

	internal static int Mask(string collection, string texture, int width, int height)
	{
		return ClothCatalog.Resolve(collection, texture, width, height);
	}

	internal static int Mask(string collection, string texture, int width, int height, string? spriteName, string? materialName)
	{
		int num = Mask(collection, texture, width, height);
		if (num >= 0)
		{
			return num;
		}
		if (collection == "Texture2D")
		{
			if (!string.IsNullOrEmpty(spriteName))
			{
				return Mask(collection, spriteName, width, height);
			}
			return -1;
		}
		if (string.IsNullOrWhiteSpace(materialName))
		{
			return -1;
		}
		string text = materialName.Trim();
		int num2 = text.IndexOf(' ');
		if (num2 >= 0)
		{
			text = text.Substring(0, num2);
		}
		if (!text.StartsWith("atlas", StringComparison.Ordinal))
		{
			return -1;
		}
		return Mask(collection, text, width, height);
	}
}
