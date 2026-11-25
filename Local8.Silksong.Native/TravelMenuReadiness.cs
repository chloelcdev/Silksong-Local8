using System;
using GlobalEnums;

namespace Local8.Silksong.Native;

internal sealed class TravelMenuReadiness
{
	private readonly LocalSession s;

	private readonly PlayerSlot p;

	private readonly ActorPreparation identity;

	private readonly Func<bool> alive;

	private readonly int controlVersion;

	private readonly int animationVersion;

	private readonly bool control;

	private readonly bool controlLocked;

	private readonly bool gravityLocked;

	private readonly bool animationLocked;

	private readonly bool bench;

	private readonly bool inventory;

	internal bool Current
	{
		get
		{
			if (!identity.Current || !alive() || !p.Requested || !p.Ready || p.Down || p.Suspended || !p.Connected || p.WaitingForExit || p.Error.Length > 0 || p.Data.health <= 0)
			{
				return false;
			}
			using (s.Context.Enter(p))
			{
				HeroController hero = p.Hero;
				HeroControllerStates cState = hero.cState;
				return !cState.dead && !cState.hazardDeath && !cState.hazardRespawning && !cState.transitioning && !cState.isInCutsceneMovement && !cState.isBinding && !cState.recoiling && HeroController.ControlVersion == controlVersion && hero.AnimationControlVersion == animationVersion && hero.controlReqlinquished == control && hero.IsBlocked(HeroLockStates.ControlLocked) == controlLocked && hero.IsBlocked(HeroLockStates.GravityLocked) == gravityLocked && hero.IsBlocked(HeroLockStates.AnimationLocked) == animationLocked && p.Data.atBench == bench && p.Data.isInventoryOpen == inventory && !s.Rescue.IsGhost(p);
			}
		}
	}

	internal TravelMenuReadiness(LocalSession s, PlayerSlot p, Func<bool>? alive = null)
	{
		this.s = s;
		this.p = p;
		identity = new ActorPreparation(s, p);
		this.alive = alive ?? ((Func<bool>)(() => p.Hero));
		using (s.Context.Enter(p))
		{
			HeroController hero = p.Hero;
			controlVersion = HeroController.ControlVersion;
			animationVersion = hero.AnimationControlVersion;
			control = hero.controlReqlinquished;
			controlLocked = hero.IsBlocked(HeroLockStates.ControlLocked);
			gravityLocked = hero.IsBlocked(HeroLockStates.GravityLocked);
			animationLocked = hero.IsBlocked(HeroLockStates.AnimationLocked);
			bench = p.Data.atBench;
			inventory = p.Data.isInventoryOpen;
		}
	}
}
