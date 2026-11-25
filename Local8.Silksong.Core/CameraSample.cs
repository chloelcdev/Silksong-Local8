namespace Local8.Silksong.Core;

internal readonly struct CameraSample
{
	internal readonly double X;

	internal readonly double Y;

	internal readonly double Z;

	internal readonly double Lens;

	internal bool Finite
	{
		get
		{
			if (PartyMath.Finite(X) && PartyMath.Finite(Y) && PartyMath.Finite(Z) && PartyMath.Finite(Lens))
			{
				return Lens > 0.0;
			}
			return false;
		}
	}

	internal CameraSample(double x, double y, double z, double lens)
	{
		X = x;
		Y = y;
		Z = z;
		Lens = lens;
	}
}
