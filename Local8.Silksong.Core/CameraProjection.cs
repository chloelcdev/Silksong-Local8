using System;

namespace Local8.Silksong.Core;

internal static class CameraProjection
{
	internal static double HalfFromMatrix(double diagonal, double distance, bool orthographic)
	{
		if (!PartyMath.Finite(diagonal) || !(Math.Abs(diagonal) > 1E-08) || !PartyMath.Finite(distance) || !(distance > 0.0))
		{
			return double.NaN;
		}
		return (orthographic ? 1.0 : distance) / Math.Abs(diagonal);
	}

	internal static double Aspect(double m00, double m11)
	{
		if (!PartyMath.Finite(m00) || !PartyMath.Finite(m11) || !(Math.Abs(m00) > 1E-08) || !(Math.Abs(m11) > 1E-08))
		{
			return double.NaN;
		}
		return Math.Abs(m11 / m00);
	}

	internal static double HalfHeight(double distance, double fov)
	{
		if (!PartyMath.Finite(distance) || !PartyMath.Finite(fov) || !(distance > 0.0) || !(fov > 0.0) || !(fov < 179.9))
		{
			return double.NaN;
		}
		return distance * Math.Tan(fov * Math.PI / 360.0);
	}

	internal static double Fov(double half, double distance)
	{
		if (!PartyMath.Finite(half) || !PartyMath.Finite(distance) || !(half > 0.0) || !(distance > 0.0))
		{
			return double.NaN;
		}
		return 2.0 * Math.Atan(half / distance) * 180.0 / Math.PI;
	}

	internal static double Lens(bool tk, bool ortho, double baseZoom, double baseFov, double normalHalf, double half, double distance)
	{
		if (!PartyMath.Finite(baseZoom) || baseZoom <= 0.0 || !PartyMath.Finite(baseFov) || baseFov <= 0.0 || !PartyMath.Finite(normalHalf) || normalHalf <= 0.0 || !PartyMath.Finite(half) || half <= 0.0)
		{
			return double.NaN;
		}
		if (!tk)
		{
			if (!ortho)
			{
				return Fov(half, distance);
			}
			return half;
		}
		if (!ortho)
		{
			return baseZoom * baseFov / Fov(HalfHeight(1.0, baseFov) * half / normalHalf, 1.0);
		}
		return baseZoom * normalHalf / half;
	}
}
