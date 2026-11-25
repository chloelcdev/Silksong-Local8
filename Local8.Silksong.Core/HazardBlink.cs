namespace Local8.Silksong.Core;

internal static class HazardBlink
{
	internal static float Opacity(double elapsed, double duration)
	{
		if (!PartyMath.Finite(elapsed) || !PartyMath.Finite(duration) || elapsed < 0.0 || duration <= 0.0 || elapsed >= duration)
		{
			return 1f;
		}
		if ((int)(elapsed / 0.12) % 2 != 0)
		{
			return 1f;
		}
		return 0.2f;
	}
}
