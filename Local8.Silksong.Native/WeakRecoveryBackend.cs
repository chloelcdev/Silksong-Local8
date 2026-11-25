using System;
using System.Collections.Generic;
using GlobalEnums;
using HutongGames.PlayMaker;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class WeakRecoveryBackend
{
	internal Func<HeroController, PlayerSlot?> Resolve = (HeroController h) => LocalSession.Active?.Resolve(h);

	internal Func<object?, PlayerSlot?> Target = (object? o) => LocalSession.Active?.Resolve(o);

	internal Func<PlayerSlot, int> Version = (PlayerSlot p) => (LocalSession.Active?.Context.Current != p) ? p.ControlVersion : HeroController.ControlVersion;

	internal Func<Fsm, bool> SourceAlive = (Fsm f) => (bool)f.Owner && f.Owner.isActiveAndEnabled;

	internal Func<PlayerSlot, bool> Available = (PlayerSlot p) => p.Requested && p.Ready && !p.Down && p.Error.Length == 0 && p.Data.health > 0 && (bool)p.Hero && !p.Hero.cState.dead;

	private static readonly FieldAccess.InstanceField<HeroController, HashSet<object>> Blockers = FieldAccess.Instance<HeroController, HashSet<object>>("inputBlockers");

	internal Func<PlayerSlot, bool> CanRestore = (PlayerSlot p) =>
	{
		HeroController hero = p.Hero;
		HeroControllerStates cState = hero.cState;
		LocalSession active = LocalSession.Active;
		if (!p.Connected || p.Suspended || p.WaitingForExit || !hero.isHeroInPosition || hero.IsStunned || cState.recoiling || cState.dead || cState.hazardDeath || cState.hazardRespawning || cState.transitioning || cState.isInCutsceneMovement || hero.IsBlocked(HeroLockStates.ControlLocked) || p.Data.atBench || p.Data.isInventoryOpen)
		{
			return false;
		}
		if (active != null && (!active.RoomReady || active.Manager.GameState != GameState.PLAYING || active.Manager.IsInSceneTransition || active.ActionCleanup.IsActive(p) || active.InteractionRouting.InputFor(p) || active.Recovery.Active(p) || active.Rescue.IsGhost(p) || active.Transports.Has(p)))
		{
			return false;
		}
		foreach (object item in Blockers.Get(hero))
		{
			if (item != null && (!(item is UnityEngine.Object obj) || (bool)obj))
			{
				return false;
			}
		}
		return true;
	};

	private static readonly FieldAccess.InstanceField<HeroController, HeroAnimationController> Animation = FieldAccess.Instance<HeroController, HeroAnimationController>("animCtrl");

	internal Func<PlayerSlot, bool> Animating = (PlayerSlot p) => Animation.Get(p.Hero).controlEnabled;

	internal Func<PlayerSlot, bool> AnimationLocked = (PlayerSlot p) => p.Hero.IsBlocked(HeroLockStates.AnimationLocked);

	internal Action<PlayerSlot, int> ResumeAnimation = (PlayerSlot p, int version) =>
	{
		p.Hero.StartAnimationControl(version);
	};

	internal Action<PlayerSlot> Regain = (PlayerSlot p) =>
	{
		p.Hero.RegainControl();
	};
}
