using System.Collections.Generic;

namespace Local8.Silksong.Native;

internal abstract class DeliveryBackend
{
	internal abstract long Version { get; }

	internal abstract IEnumerable<DeliveryQuestItem.ActiveItem> Items();

	internal abstract float Duration(DeliveryQuestItem.ActiveItem item);

	internal abstract int Amount(DeliveryQuestItem item);

	internal abstract void Hit(DeliveryQuestItem.ActiveItem item, bool effect, int amount);

	internal abstract IEnumerable<HeroController.DeliveryTimer> NativeTimers(PlayerSlot player);

	internal abstract void AdoptTimers(PlayerSlot player, List<HeroController.DeliveryTimer> timers);

	internal abstract void Effect(PlayerSlot player, DeliveryQuestItem item, bool spawn);
}
