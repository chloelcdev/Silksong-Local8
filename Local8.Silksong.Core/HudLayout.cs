using System;

namespace Local8.Silksong.Core;

internal readonly struct HudLayout
{
	internal const double CardWidth = 236.0;

	internal const double CardHeight = 118.0;

	internal const double GapX = 16.0;

	internal const double GapY = 12.0;

	internal readonly double Scale;

	internal readonly double Left;

	internal readonly double Top;

	internal readonly double Width;

	internal readonly double Height;

	internal readonly int Count;

	internal readonly int Columns;

	internal readonly int Rows;

	private HudLayout(double scale, double left, double top, int count, int columns, int rows)
	{
		Scale = scale;
		Left = left;
		Top = top;
		Count = count;
		Columns = columns;
		Rows = rows;
		Width = (double)columns * 236.0 + (double)Math.Max(0, columns - 1) * 16.0;
		Height = (double)rows * 118.0 + (double)Math.Max(0, rows - 1) * 12.0;
	}

	internal static HudLayout Fit(double width, double height, int count, double userScale, int anchor, int rowMode = 0)
	{
		if (!PartyMath.Finite(width) || !PartyMath.Finite(height) || width < 1.0 || height < 1.0 || count < 1)
		{
			return default;
		}
		count = Math.Min(8, count);
		if (!PartyMath.Finite(userScale))
		{
			userScale = 1.0;
		}
		userScale = PartyMath.Clamp(userScale, 0.7, 1.4);
		int num = ((rowMode == 1) ? count : Math.Min(4, count));
		int num2 = (count + num - 1) / num;
		double num3 = (double)num * 236.0 + (double)(num - 1) * 16.0;
		double num4 = (double)num2 * 118.0 + (double)(num2 - 1) * 12.0;
		double num5 = Math.Min(18.0, Math.Min(width, height) * 0.025);
		double val = Math.Min(width / 1280.0, height / 720.0) * userScale;
		val = Math.Min(val, Math.Min((width - num5 * 2.0) / num3, (height - num5 * 2.0) / num4));
		if (val <= 0.0)
		{
			return default;
		}
		double num6 = width / val;
		double num7 = height / val;
		return new HudLayout(val, (num6 - num3) * 0.5, (anchor == 1) ? (num7 - num4 - num5 / val) : (num5 / val), count, num, num2);
	}

	internal double X(int ordinal)
	{
		int num = ordinal / Math.Max(1, Columns);
		int num2 = Math.Min(Columns, Count - num * Columns);
		return Left + (double)(Columns - num2) * 252.0 * 0.5 + (double)(ordinal % Math.Max(1, Columns)) * 252.0;
	}

	internal double Y(int ordinal)
	{
		return Top + (double)(ordinal / Math.Max(1, Columns)) * 130.0;
	}

	internal static int MaskColumns(int maximum, int blue)
	{
		return Math.Min(10, Math.Min(20, Math.Max(1, maximum)) + Math.Min(20, Math.Max(0, blue)));
	}

	internal static double CenteredRow(int count, double step, double itemWidth, double width = 236.0)
	{
		return Math.Max(0.0, (width - (double)(Math.Max(1, count) - 1) * step - itemWidth) * 0.5);
	}

	internal static double Ratio(int value, int capacity)
	{
		if (capacity > 0)
		{
			return PartyMath.Clamp((double)value / (double)capacity, 0.0, 1.0);
		}
		return 0.0;
	}

	internal static bool Barycentric(double x, double y, double ax, double ay, double bx, double by, double cx, double cy, out double a, out double b, out double c)
	{
		a = (b = (c = 0.0));
		double num = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy);
		if (!PartyMath.Finite(num) || Math.Abs(num) < 1E-12)
		{
			return false;
		}
		a = ((by - cy) * (x - cx) + (cx - bx) * (y - cy)) / num;
		b = ((cy - ay) * (x - cx) + (ax - cx) * (y - cy)) / num;
		c = 1.0 - a - b;
		if (PartyMath.Finite(a) && PartyMath.Finite(b) && PartyMath.Finite(c) && a >= -1E-06 && b >= -1E-06)
		{
			return c >= -1E-06;
		}
		return false;
	}
}
