using System;

namespace Local8.Silksong.Core;

internal struct RescueMotion
{
	internal const double RampSeconds = 0.35;

	internal const double RevealSeconds = 0.4;

	internal double X;

	internal double Y;

	internal void Reset()
	{
		X = (Y = 0.0);
	}

	internal void StopX()
	{
		X = 0.0;
	}

	internal void StopY()
	{
		Y = 0.0;
	}

	internal void Step(double x, double y, double maximum, double dt, out double dx, out double dy, double distance = double.PositiveInfinity)
	{
		dx = (dy = 0.0);
		if (PartyMath.Finite(maximum) && !(maximum <= 0.0) && PartyMath.Finite(dt) && !(dt <= 0.0))
		{
			dt = Math.Min(dt, 0.05);
			if (!PartyMath.Finite(x) || !PartyMath.Finite(y))
			{
				x = (y = 0.0);
			}
			double num = Math.Sqrt(x * x + y * y);
			if (num > 1.0)
			{
				x /= num;
				y /= num;
			}
			double num2 = maximum / 0.35;
			double num3 = maximum;
			if (PartyMath.Finite(distance))
			{
				num3 = Math.Min(num3, Math.Sqrt(2.0 * num2 * Math.Max(0.0, distance)) * 0.85);
			}
			double num4 = x * num3;
			double num5 = y * num3;
			double num6 = X;
			double num7 = Y;
			double num8 = num4 - X;
			double num9 = num5 - Y;
			double num10 = Math.Sqrt(num8 * num8 + num9 * num9);
			double num11 = num2 * dt;
			if (num10 > num11)
			{
				num8 *= num11 / num10;
				num9 *= num11 / num10;
			}
			X += num8;
			Y += num9;
			double num12 = Math.Sqrt(X * X + Y * Y);
			if (num12 > maximum)
			{
				X *= maximum / num12;
				Y *= maximum / num12;
			}
			double num13 = Math.Sqrt(num6 * num6 + num7 * num7);
			if (num13 > maximum)
			{
				num6 *= maximum / num13;
				num7 *= maximum / num13;
			}
			dx = (num6 + X) * 0.5 * dt;
			dy = (num7 + Y) * 0.5 * dt;
		}
	}

	internal static double Opacity(double elapsed)
	{
		double num = (PartyMath.Finite(elapsed) ? PartyMath.Clamp(elapsed / 0.4, 0.0, 1.0) : 1.0);
		return num * num * (3.0 - 2.0 * num);
	}
}
