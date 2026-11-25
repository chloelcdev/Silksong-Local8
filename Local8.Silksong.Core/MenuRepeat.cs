namespace Local8.Silksong.Core;

internal sealed class MenuRepeat
{
	private int held;

	private double next;

	internal int Tick(int direction, double now)
	{
		if (!PartyMath.Finite(now))
		{
			Reset();
			return 0;
		}
		if (direction == 0)
		{
			Reset();
			return 0;
		}
		if (direction != held)
		{
			held = direction;
			next = now + 0.36;
			return direction;
		}
		if (now < next)
		{
			return 0;
		}
		next = now + 0.09;
		return direction;
	}

	internal void Reset()
	{
		held = 0;
		next = 0.0;
	}
}
