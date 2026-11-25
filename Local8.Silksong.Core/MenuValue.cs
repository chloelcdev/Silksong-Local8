using System;

namespace Local8.Silksong.Core;

internal static class MenuValue
{
	internal static double Snap(double value, double minimum, double maximum, double step)
	{
		if (!PartyMath.Finite(minimum) || !PartyMath.Finite(maximum) || maximum < minimum)
		{
			return 0.0;
		}
		if (!PartyMath.Finite(value))
		{
			value = minimum;
		}
		value = PartyMath.Clamp(value, minimum, maximum);
		if (!PartyMath.Finite(step) || step <= 0.0)
		{
			return value;
		}
		return PartyMath.Clamp(minimum + Math.Round((value - minimum) / step, MidpointRounding.AwayFromZero) * step, minimum, maximum);
	}

	internal static double Adjust(double value, double minimum, double maximum, double step, int direction)
	{
		if (!PartyMath.Finite(step) || step <= 0.0)
		{
			return Snap(value, minimum, maximum, step);
		}
		value = Snap(value, minimum, maximum, step);
		return Snap(value + (double)Math.Sign(direction) * step, minimum, maximum, step);
	}
}
