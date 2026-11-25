namespace Local8.Silksong.Core;

internal readonly struct CameraPose
{
	internal readonly double X;

	internal readonly double Y;

	internal readonly double Half;

	internal bool Finite
	{
		get
		{
			if (PartyMath.Finite(X) && PartyMath.Finite(Y) && PartyMath.Finite(Half))
			{
				return Half > 0.0;
			}
			return false;
		}
	}

	internal CameraPose(double x, double y, double half)
	{
		X = x;
		Y = y;
		Half = half;
	}
}
