namespace Local8.Silksong.Native;

internal abstract class TransportBody
{
	internal virtual void NativeStep()
	{
	}

	internal abstract void Hold(PlayerSlot pilot);

	internal abstract bool Land(PlayerSlot pilot);

	internal abstract void Release(bool completed);
}
