namespace Local8.Silksong.Core;

internal sealed class MenuSoundGate
{
	private int frame = -1;

	private double at = -1.0;

	private MenuSound previous;

	internal bool Accept(MenuSound sound, int currentFrame, double now)
	{
		if (currentFrame < 0 || !PartyMath.Finite(now) || now < 0.0 || currentFrame == frame)
		{
			return false;
		}
		double num = sound switch
		{
			MenuSound.Slider => 0.08, 
			MenuSound.Select => 0.06, 
			_ => 0.025, 
		};
		if (now >= at && sound == previous && now - at < num)
		{
			return false;
		}
		frame = currentFrame;
		at = now;
		previous = sound;
		return true;
	}

	internal void Reset()
	{
		frame = -1;
		at = -1.0;
		previous = MenuSound.Select;
	}
}
