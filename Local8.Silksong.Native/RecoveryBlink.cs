using System;

namespace Local8.Silksong.Native;

internal abstract class RecoveryBlink : IDisposable
{
	internal abstract bool Current { get; }

	internal abstract void Show(float opacity);

	public abstract void Dispose();
}
