using System;

namespace Local8.Silksong.Core;

internal sealed class PartyMarkerLayout
{
	private readonly MenuBounds[] placed = new MenuBounds[8];

	private readonly MenuBounds[] reserved = new MenuBounds[4];

	private readonly double[] xs = new double[32];

	private readonly double[] ys = new double[32];

	private int count;

	private int obstacles;

	private MenuBounds area;

	internal void Begin(MenuBounds viewport)
	{
		count = (obstacles = 0);
		area = ((viewport.Valid && viewport.Width > 40.0 && viewport.Height > 40.0) ? new MenuBounds(viewport.X + 12.0, viewport.Y + 12.0, viewport.Width - 24.0, viewport.Height - 24.0) : default(MenuBounds));
	}

	internal void Reserve(MenuBounds bounds)
	{
		if (bounds.Valid && obstacles < reserved.Length)
		{
			reserved[obstacles++] = bounds;
		}
	}

	internal bool Place(double x, double y, double width, double height, bool edge, out MenuBounds result, out double dx, out double dy)
	{
		result = default;
		dx = (dy = 0.0);
		if (!area.Valid || count >= 8 || !PartyMath.Finite(x) || !PartyMath.Finite(y) || !PartyMath.Finite(width) || !PartyMath.Finite(height) || width <= 0.0 || height <= 0.0 || width > area.Width || height > area.Height)
		{
			return false;
		}
		double num = PartyMath.Clamp(x - width * 0.5, area.X, area.X + area.Width - width);
		double num2 = PartyMath.Clamp(y - height, area.Y, area.Y + area.Height - height);
		bool flag = true;
		if (edge)
		{
			dx = x - area.CenterX;
			dy = y - area.CenterY;
			double num3 = Math.Sqrt(dx * dx + dy * dy);
			if (!PartyMath.Finite(num3) || num3 < 0.001)
			{
				return false;
			}
			dx /= num3;
			dy /= num3;
			double num4 = ((Math.Abs(dx) < 1E-09) ? double.MaxValue : ((area.Width - width) * 0.5 / Math.Abs(dx)));
			double num5 = ((Math.Abs(dy) < 1E-09) ? double.MaxValue : ((area.Height - height) * 0.5 / Math.Abs(dy)));
			double num6 = Math.Min(num4, num5);
			num = area.CenterX + dx * num6 - width * 0.5;
			num2 = area.CenterY + dy * num6 - height * 0.5;
			flag = num4 < num5;
		}
		int num7 = 0;
		int num8 = 0;
		Add(xs, ref num7, num, area.X, area.X + area.Width - width);
		Add(ys, ref num8, num2, area.Y, area.Y + area.Height - height);
		Add(xs, ref num7, area.X, area.X, area.X + area.Width - width);
		Add(xs, ref num7, area.X + area.Width - width, area.X, area.X + area.Width - width);
		Add(ys, ref num8, area.Y, area.Y, area.Y + area.Height - height);
		Add(ys, ref num8, area.Y + area.Height - height, area.Y, area.Y + area.Height - height);
		for (int i = 0; i < obstacles + count; i++)
		{
			MenuBounds menuBounds = ((i < obstacles) ? reserved[i] : placed[i - obstacles]);
			Add(xs, ref num7, menuBounds.X - width - 4.0, area.X, area.X + area.Width - width);
			Add(xs, ref num7, menuBounds.X + menuBounds.Width + 4.0, area.X, area.X + area.Width - width);
			Add(ys, ref num8, menuBounds.Y - height - 4.0, area.Y, area.Y + area.Height - height);
			Add(ys, ref num8, menuBounds.Y + menuBounds.Height + 4.0, area.Y, area.Y + area.Height - height);
		}
		double num9 = double.MaxValue;
		for (int j = 0; j < num8; j++)
		{
			for (int k = 0; k < num7; k++)
			{
				double num10 = xs[k] - num;
				double num11 = ys[j] - num2;
				double num12 = num10 * num10 * (double)((!(edge & flag)) ? 1 : 4) + num11 * num11 * (double)((!edge || flag) ? 1 : 4);
				if (!(num12 >= num9))
				{
					MenuBounds menuBounds2 = new MenuBounds(xs[k], ys[j], width, height);
					if (!Blocked(menuBounds2))
					{
						num9 = num12;
						result = menuBounds2;
					}
				}
			}
		}
		if (num9 == double.MaxValue)
		{
			return false;
		}
		placed[count++] = result;
		return true;
	}

	private static void Add(double[] values, ref int count, double value, double min, double max)
	{
		if (value < min - 0.001 || value > max + 0.001)
		{
			return;
		}
		value = PartyMath.Clamp(value, min, max);
		for (int i = 0; i < count; i++)
		{
			if (Math.Abs(values[i] - value) < 0.001)
			{
				return;
			}
		}
		if (count < values.Length)
		{
			values[count++] = value;
		}
	}

	private bool Blocked(MenuBounds candidate)
	{
		for (int i = 0; i < count; i++)
		{
			if (Intersects(candidate, placed[i]))
			{
				return true;
			}
		}
		for (int j = 0; j < obstacles; j++)
		{
			if (Intersects(candidate, reserved[j]))
			{
				return true;
			}
		}
		return false;
	}

	internal static bool Intersects(MenuBounds a, MenuBounds b)
	{
		if (a.X < b.X + b.Width + 3.0 && b.X < a.X + a.Width + 3.0 && a.Y < b.Y + b.Height + 3.0)
		{
			return b.Y < a.Y + a.Height + 3.0;
		}
		return false;
	}
}
