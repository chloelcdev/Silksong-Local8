using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal abstract class CameraEntryBackend
{
	internal abstract int Scene { get; }

	internal abstract bool TryEntry(int scene, out CameraEntryPoint point);
}
