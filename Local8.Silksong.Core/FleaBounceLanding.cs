using System;

namespace Local8.Silksong.Core;

internal struct FleaBounceLanding
{
	private const float StartRadius = 1.35f;

	private const float LowerFloor = 0.9f;

	private double lastStep;

	private float floor;

	private bool airborne;

	private bool pendingFloor;

	internal bool EnteredCourse { get; private set; }

	internal bool Observe(float launchFloor, float? support, double step, double sincePlacement, float horizontal, float vertical)
	{
		if (step <= lastStep)
		{
			return false;
		}
		lastStep = step;
		if (!support.HasValue && Math.Abs(vertical) > 0.3f)
		{
			airborne = true;
		}
		bool flag = Math.Abs(horizontal) > 1.35f;
		bool flag2 = vertical < -0.9f;
		if (airborne && (flag | flag2))
		{
			EnteredCourse = true;
		}
		if (EnteredCourse && !(sincePlacement < 0.45) && support.HasValue)
		{
			float valueOrDefault = support.GetValueOrDefault();
			if (flag || !(valueOrDefault >= launchFloor - 0.9f))
			{
				bool result = pendingFloor && Math.Abs(valueOrDefault - floor) < 0.18f;
				floor = valueOrDefault;
				pendingFloor = true;
				return result;
			}
		}
		pendingFloor = false;
		return false;
	}
}
