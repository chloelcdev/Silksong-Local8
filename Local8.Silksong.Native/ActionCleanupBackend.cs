namespace Local8.Silksong.Native;

internal abstract class ActionCleanupBackend
{
	internal abstract void Apply(PlayerSlot player, ActionCleanupPhase phase);
}
