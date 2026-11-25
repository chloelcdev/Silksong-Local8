using System;

namespace Local8.Silksong.Core;

internal static class CameraFramingGeometry
{
	internal static double Required(CameraBox box, double x, double y, double aspect, double pad = 0.35)
	{
		return Math.Max(Math.Max(y - box.MinY, box.MaxY - y) + pad, (Math.Max(x - box.MinX, box.MaxX - x) + pad) / aspect);
	}

	internal static bool Contains(CameraBox box, double x, double y, double half, double aspect, double pad = 0.15)
	{
		if (box.MinX >= x - half * aspect + pad - 1E-07 && box.MaxX <= x + half * aspect - pad + 1E-07 && box.MinY >= y - half + pad - 1E-07)
		{
			return box.MaxY <= y + half - pad + 1E-07;
		}
		return false;
	}

	internal static double AxisTarget(double target, double low, double high, double half, double roomLow, double roomHigh, double native)
	{
		double num = roomLow + half;
		double num2 = roomHigh - half;
		if (num2 < num)
		{
			return native;
		}
		double num3 = high - half + 0.35;
		double num4 = low + half - 0.35;
		if (num3 <= num4)
		{
			double num5 = Math.Max(num, num3);
			double num6 = Math.Min(num2, num4);
			if (num5 <= num6)
			{
				return PartyMath.Clamp(target, num5, num6);
			}
		}
		return PartyMath.Clamp(target, num, num2);
	}

	internal static double LockTarget(double target, double low, double high, double half, double lockLow, double lockHigh)
	{
		double num = Math.Max(lockLow, high - half + 0.35);
		double num2 = Math.Min(lockHigh, low + half - 0.35);
		if (!(num <= num2))
		{
			return target;
		}
		return PartyMath.Clamp(target, num, num2);
	}

	internal static double RoomCap(CameraBox room, double normal, double ratio, double aspect)
	{
		return Math.Max(normal, Math.Min(normal * ratio, Math.Min((room.MaxX - room.MinX) * 0.5 / aspect, (room.MaxY - room.MinY) * 0.5)));
	}

	internal static double LegalHalf(double x, double y, CameraBox room, double aspect, double normal, double maximum)
	{
		double num = maximum;
		if (room.MaxX - room.MinX >= normal * aspect * 2.0)
		{
			num = Math.Min(num, Math.Min(x - room.MinX, room.MaxX - x) / aspect);
		}
		if (room.MaxY - room.MinY >= normal * 2.0)
		{
			num = Math.Min(num, Math.Min(y - room.MinY, room.MaxY - y));
		}
		return Math.Max(normal, num);
	}
}
