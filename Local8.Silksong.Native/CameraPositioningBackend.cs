namespace Local8.Silksong.Native;

internal abstract class CameraPositioningBackend
{
	internal abstract bool Positioning { get; set; }

	internal abstract object? Positioner { get; }

	internal abstract int Mode(object camera);

	internal abstract void SetMode(object camera, int mode);

	internal abstract object? Handle(object camera);

	internal abstract void ClearHandle(object camera);

	internal abstract object Scene(object camera);

	internal abstract bool Current(object camera, object scene);

	internal abstract bool MayRestore(object camera, object scene);

	internal abstract int RestoreMode(object camera, int previous);

	internal virtual void Restored()
	{
	}
}
