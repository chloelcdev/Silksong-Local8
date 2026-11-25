namespace Local8.Silksong.Native;

internal abstract class LiftCameraBackend
{
	internal abstract int Mode(object camera);

	internal abstract void SetMode(object camera, int mode);

	internal virtual void RestoreMode(object camera, int mode)
	{
		SetMode(camera, mode);
	}

	internal abstract bool MayRestore(object camera);

	internal virtual void Restored()
	{
	}
}
