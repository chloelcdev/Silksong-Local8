using System;

namespace Local8.Silksong.Native;

internal abstract class MemoryBackend
{
	internal abstract void Enter(PlayerSlot player);

	internal abstract void Exit(PlayerSlot player, HeroItemsState state, Func<bool> current);
}
