namespace Local8.Silksong.Core;

internal readonly struct CameraLockBounds
{
	internal readonly double MinX;

	internal readonly double MaxX;

	internal readonly double MinY;

	internal readonly double MaxY;

	internal readonly bool Active;

	internal CameraLockBounds(double minX, double maxX, double minY, double maxY)
	{
		MinX = minX;
		MaxX = maxX;
		MinY = minY;
		MaxY = maxY;
		Active = PartyMath.Finite(minX) && PartyMath.Finite(maxX) && PartyMath.Finite(minY) && PartyMath.Finite(maxY) && maxX >= minX && maxY >= minY;
	}
}
