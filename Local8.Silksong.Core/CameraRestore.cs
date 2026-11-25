namespace Local8.Silksong.Core;

internal readonly struct CameraRestore
{
	internal readonly CameraSample Value;

	internal readonly bool Position;

	internal readonly bool Lens;

	internal CameraRestore(CameraSample value, bool position, bool lens)
	{
		Value = value;
		Position = position;
		Lens = lens;
	}
}
