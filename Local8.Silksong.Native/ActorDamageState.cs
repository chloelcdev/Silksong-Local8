using GlobalEnums;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal readonly struct ActorDamageState
{
	private readonly LocalSession session;

	private readonly PlayerSlot player;

	private readonly ActorHandle handle;

	private readonly HeroController hero;

	private readonly PlayerData data;

	private readonly DamageMode mode;

	private readonly bool invincible;

	internal ActorDamageState(LocalSession session, PlayerSlot player)
	{
		this.session = session;
		this.player = player;
		handle = player.Handle;
		hero = player.Hero;
		data = player.Data;
		mode = hero.damageMode;
		invincible = data.isInvincible;
	}

	internal void Restore()
	{
		if (!(player.Handle != handle) && (object)player.Hero == hero && player.Data == data && session.IsCurrent(player) && hero.damageMode == DamageMode.FULL_DAMAGE && !data.isInvincible)
		{
			hero.damageMode = mode;
			data.isInvincible = invincible;
		}
	}
}
