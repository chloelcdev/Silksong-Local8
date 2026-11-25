namespace Local8.Silksong.Native;

internal abstract class InteractionPromptBackend
{
	internal abstract bool Allowed(PlayerSlot p);

	internal abstract InteractableBase? Select(PlayerSlot p);

	internal abstract InteractionPromptView? Create(PlayerSlot p, InteractableBase source);
}
