namespace Local8.Silksong.Native;

internal abstract class InteractionPromptView
{
	internal abstract bool Current { get; }

	internal abstract void Show();

	internal abstract void Release();
}
