using System;
using UnityEngine;

namespace Local8.Silksong.Native;

internal abstract class ArenaBackend
{
	internal abstract object Scene { get; }

	internal abstract bool Blocked { get; }

	internal virtual float RetryStep => 0f;

	internal abstract bool Current(object host, object scene);

	internal abstract bool Started(object host);

	internal abstract object? Region(object host);

	internal virtual object? CameraRegion(object host)
	{
		return null;
	}

	internal virtual bool RegionCurrent(object region)
	{
		return true;
	}

	internal virtual bool Fighting(object host)
	{
		return false;
	}

	internal virtual bool Finished(object host)
	{
		return false;
	}

	internal virtual float Distance(PlayerSlot actor, PlayerSlot anchor)
	{
		return 0f;
	}

	internal abstract bool Available(PlayerSlot p);

	internal abstract bool Grounded(PlayerSlot p);

	internal abstract bool Inside(object region, PlayerSlot p);

	internal abstract bool Landing(object region, PlayerSlot anchor, PlayerSlot actor, out Vector3 point);

	internal abstract void Move(object region, PlayerSlot p, Vector3 point, Func<bool> allowed);

	internal virtual void Finish()
	{
	}
}
