using System;

namespace Local8.Silksong.Native;

internal abstract class RescueReveal : IDisposable
{
	internal abstract void Show(float opacity);

	public abstract void Dispose();
}
