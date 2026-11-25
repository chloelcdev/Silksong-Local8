namespace Local8.Silksong.Core;

internal sealed class MenuTooltip
{
	private string text = "";

	private double since;

	internal bool Ready(string next, double now)
	{
		if (!PartyMath.Finite(now) || string.IsNullOrEmpty(next))
		{
			Reset();
			return false;
		}
		if (text != next || now < since)
		{
			text = next;
			since = now;
			return false;
		}
		return now - since >= 0.4;
	}

	internal void Reset()
	{
		text = "";
		since = 0.0;
	}

	internal static MenuBounds Place(double x, double y, double width, double height, double screenWidth, double screenHeight)
	{
		if (!PartyMath.Finite(x) || !PartyMath.Finite(y) || !PartyMath.Finite(width) || !PartyMath.Finite(height) || !PartyMath.Finite(screenWidth) || !PartyMath.Finite(screenHeight) || screenWidth < 40.0 || screenHeight < 40.0)
		{
			return default;
		}
		width = PartyMath.Clamp(width, 32.0, screenWidth - 16.0);
		height = PartyMath.Clamp(height, 24.0, screenHeight - 16.0);
		double num = y + 20.0;
		if (num + height > screenHeight - 8.0)
		{
			num = y - height - 14.0;
		}
		return new MenuBounds(PartyMath.Clamp(x + 18.0, 8.0, screenWidth - width - 8.0), PartyMath.Clamp(num, 8.0, screenHeight - height - 8.0), width, height);
	}
}
