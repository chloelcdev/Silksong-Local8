namespace Local8.Silksong.Core;

internal readonly struct CameraEntryPoint
{
	internal readonly int Scene;

	internal readonly double X;

	internal readonly double Y;

	internal readonly bool Valid;

	internal CameraEntryPoint(int scene, double x, double y)
	{
		Scene = scene;
		X = x;
		Y = y;
		Valid = PartyMath.Finite(x) && PartyMath.Finite(y);
	}

	internal bool Same(CameraEntryPoint other)
	{
		if (Valid && other.Valid && Scene == other.Scene && X == other.X)
		{
			return Y == other.Y;
		}
		return false;
	}
}
