namespace Local8.Silksong.Core;

internal readonly struct CameraBox
{
	internal readonly double MinX;

	internal readonly double MaxX;

	internal readonly double MinY;

	internal readonly double MaxY;

	internal bool Finite
	{
		get
		{
			if (PartyMath.Finite(MinX) && PartyMath.Finite(MaxX) && PartyMath.Finite(MinY) && PartyMath.Finite(MaxY) && MaxX > MinX)
			{
				return MaxY > MinY;
			}
			return false;
		}
	}

	internal CameraBox(double minX, double maxX, double minY, double maxY)
	{
		MinX = minX;
		MaxX = maxX;
		MinY = minY;
		MaxY = maxY;
	}
}
