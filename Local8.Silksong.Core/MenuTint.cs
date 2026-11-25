using System;

namespace Local8.Silksong.Core;

internal readonly struct MenuTint
{
	internal readonly byte R;

	internal readonly byte G;

	internal readonly byte B;

	internal string Hex => R.ToString("x2") + G.ToString("x2") + B.ToString("x2");

	internal MenuTint(byte r, byte g, byte b)
	{
		R = r;
		G = g;
		B = b;
	}

	internal static MenuTint Blend(MenuTint a, MenuTint b, double t)
	{
		t = (PartyMath.Finite(t) ? Math.Max(0.0, Math.Min(1.0, t)) : 0.0);
		return new MenuTint((byte)Math.Round((double)(int)a.R + (double)(b.R - a.R) * t), (byte)Math.Round((double)(int)a.G + (double)(b.G - a.G) * t), (byte)Math.Round((double)(int)a.B + (double)(b.B - a.B) * t));
	}
}
