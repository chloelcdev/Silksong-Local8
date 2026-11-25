using InControl;

namespace Local8.Silksong.Native;

internal abstract class SlotExitBackend
{
	internal abstract void Apply(PlayerSlot player, SlotExitPhase phase, HeroActions? actions, HeroActions? primaryActions, InputDevice device);
}
