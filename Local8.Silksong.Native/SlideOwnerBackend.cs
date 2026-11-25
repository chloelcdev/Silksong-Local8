namespace Local8.Silksong.Native;

internal abstract class SlideOwnerBackend
{
	internal abstract PlayerSlot? Owner(SlideSurface surface);

	internal abstract bool Retired(SlideSurface surface);

	internal abstract bool Exists(SlideSurface surface);

	internal abstract void Cancel(SlideSurface surface);

	internal abstract void ClearContact(SlideSurface surface);
}
