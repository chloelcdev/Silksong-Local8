namespace Local8.Silksong.Native;

internal abstract class HealingBackend
{
	internal abstract float Distance(PlayerSlot donor, PlayerSlot target);

	internal abstract void Heal(PlayerSlot target, int masks);
}
