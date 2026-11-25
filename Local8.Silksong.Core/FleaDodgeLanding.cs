using System;

namespace Local8.Silksong.Core;

internal struct FleaDodgeLanding
{
	internal const float FloorDrop = 1.35f;

	private float launch;

	private float lowFloor;

	private double lastStep;

	private bool armed;

	private bool lowerContact;

	internal bool Observe(float expected, float? support, double step)
	{
		if (!armed)
		{
			if (support.HasValue)
			{
				float valueOrDefault = support.GetValueOrDefault();
				if (Math.Abs(valueOrDefault - expected) < 0.55f)
				{
					launch = valueOrDefault;
					armed = true;
				}
			}
			return false;
		}
		if (support.HasValue)
		{
			float valueOrDefault2 = support.GetValueOrDefault();
			if (!(valueOrDefault2 >= launch - 1.35f))
			{
				if (lowerContact && Math.Abs(lowFloor - valueOrDefault2) < 0.18f)
				{
					return step > lastStep;
				}
				lowFloor = valueOrDefault2;
				lastStep = step;
				lowerContact = true;
				return false;
			}
		}
		lowerContact = false;
		return false;
	}
}
