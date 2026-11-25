namespace Local8.Silksong.Core;

internal sealed class SilkHudRefresh
{
	private int pending;

	private int observations;

	internal bool Observe(SilkHudMode desired, int activeParents, bool initialized, bool presentable)
	{
		if (!initialized || !presentable || activeParents == 0 || activeParents == (int)desired)
		{
			Reset();
			return false;
		}
		int num = ((int)desired << 3) | activeParents;
		if (num != pending)
		{
			pending = num;
			observations = 1;
			return false;
		}
		if (++observations < 2)
		{
			return false;
		}
		Reset();
		return true;
	}

	internal void Reset()
	{
		pending = (observations = 0);
	}
}
