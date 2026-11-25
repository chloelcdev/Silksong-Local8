using System;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal readonly struct ActorPreparation
{
	private readonly LocalSession session;

	private readonly PlayerSlot player;

	private readonly ActorHandle handle;

	private readonly HeroController hero;

	private readonly PlayerData data;

	internal bool Current
	{
		get
		{
			if (session != null && player.Handle == handle && (object)player.Hero == hero && player.Data == data)
			{
				return session.IsCurrent(player);
			}
			return false;
		}
	}

	internal ActorPreparation(LocalSession session, PlayerSlot player)
	{
		this.session = session;
		this.player = player;
		handle = player.Handle;
		hero = player.Hero;
		data = player.Data;
	}

	internal void Require()
	{
		if (!Current || LocalSession.Active != session || !player.Requested || !player.Ready || session.Context.Current != player || session.Context.IsTargetSelection || !session.NativeStateCurrent || session.ActionCleanup.IsActive(player))
		{
			throw new InvalidOperationException("La preparación de esta Hornet se interrumpió porque cambió su cuerpo o contexto, o ya se estaban cancelando sus acciones.");
		}
	}

	internal void CancelActions(bool preserveDamage = false)
	{
		Require();
		session.CancelOwnedActions(player, preserveDamage);
		Require();
	}

	internal void StopCoroutines()
	{
		Require();
		hero.StopAllCoroutines();
		Require();
	}
}
