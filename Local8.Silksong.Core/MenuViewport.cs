using System;

namespace Local8.Silksong.Core;

internal readonly struct MenuViewport
{
	internal readonly double Scale;

	internal readonly double X;

	internal readonly double Y;

	internal readonly double Width;

	internal readonly double Height;

	private MenuViewport(double scale, double x, double y, double width, double height)
	{
		Scale = scale;
		X = x;
		Y = y;
		Width = width;
		Height = height;
	}

	internal static MenuViewport Fit(double screenWidth, double screenHeight, double width, double height, double padX = 40.0, double padY = 25.0)
	{
		if (!PartyMath.Finite(screenWidth) || !PartyMath.Finite(screenHeight) || screenWidth <= 0.0 || screenHeight <= 0.0 || !PartyMath.Finite(width) || !PartyMath.Finite(height) || width <= 0.0 || height <= 0.0 || !PartyMath.Finite(padX) || !PartyMath.Finite(padY) || padX < 0.0 || padY < 0.0)
		{
			return default;
		}
		double num = Math.Min(screenWidth / (width + padX * 2.0), screenHeight / (height + padY * 2.0));
		return new MenuViewport(num, (screenWidth / num - width) * 0.5, (screenHeight / num - height) * 0.5, width, height);
	}
}
