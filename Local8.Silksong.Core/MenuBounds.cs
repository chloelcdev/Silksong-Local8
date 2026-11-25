namespace Local8.Silksong.Core;

internal readonly struct MenuBounds
{
	internal readonly double X;

	internal readonly double Y;

	internal readonly double Width;

	internal readonly double Height;

	internal bool Valid
	{
		get
		{
			if (PartyMath.Finite(X) && PartyMath.Finite(Y) && PartyMath.Finite(Width) && PartyMath.Finite(Height) && Width > 0.0)
			{
				return Height > 0.0;
			}
			return false;
		}
	}

	internal double CenterX => X + Width * 0.5;

	internal double CenterY => Y + Height * 0.5;

	internal MenuBounds(double x, double y, double width, double height)
	{
		X = x;
		Y = y;
		Width = width;
		Height = height;
	}
}
