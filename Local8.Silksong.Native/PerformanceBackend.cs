using System;
using UnityEngine;

namespace Local8.Silksong.Native;

internal abstract class PerformanceBackend
{
	internal abstract object? Current { get; set; }

	internal virtual bool Exists(object region)
	{
		return true;
	}

	internal abstract bool Available(object region);

	internal abstract bool Playing(object region);

	internal abstract void Stop(object region);

	internal virtual void Silence(object region)
	{
	}

	internal abstract HeroPerformanceRegion.AffectedState Affected(object region, Transform target, bool unlimited);

	internal abstract HeroPerformanceRegion.AffectedState AffectedRadius(object region, Transform target, float radius);

	internal abstract bool InRange(object region, Vector2 point, float range);

	internal abstract Action? Notification(bool started);

	internal virtual PlayerSlot? Owner(Delegate callback)
	{
		return null;
	}
}
