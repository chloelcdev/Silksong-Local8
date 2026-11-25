using System;
using UnityEngine;

namespace Local8.Silksong.Native;

internal abstract class RescueVisual : IDisposable
{
	internal abstract string Source { get; }

	internal abstract void Move(Vector3 at, float delta, bool paused);

	internal virtual void Arrived(Vector3 at)
	{
	}

	public abstract void Dispose();
}
