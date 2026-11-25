using System;
using System.Collections.Generic;
using GlobalEnums;
using HutongGames.PlayMaker;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class WeaknessBackend
{
	private static readonly FieldAccess.InstanceField<HeroController, HashSet<object>> Blockers = FieldAccess.Instance<HeroController, HashSet<object>>("inputBlockers");

	private static readonly FieldAccess.InstanceField<HeroController, HeroAnimationController> Animation = FieldAccess.Instance<HeroController, HeroAnimationController>("animCtrl");

	internal Func<HeroController, PlayerSlot?> Resolve = (HeroController h) => LocalSession.Active?.Resolve(h);

	internal Func<tk2dSpriteAnimator, PlayerSlot?> SpriteOwner = (tk2dSpriteAnimator a) => LocalSession.Active?.Resolve(a);

	internal Func<object?, PlayerSlot?> TargetOwner = (object? o) => LocalSession.Active?.Resolve(o);

	internal Func<PlayerSlot, GameObject> Body = (PlayerSlot p) => p.Hero.gameObject;

	internal Func<PlayerSlot, bool> Available = (PlayerSlot p) => p.Requested && p.Ready && !p.Down && p.Error.Length == 0 && p.Data.health > 0 && (bool)p.Hero && !p.Hero.cState.dead;

	internal Func<Fsm, bool> SourceAlive = (Fsm f) => (bool)f.Owner && f.Owner.isActiveAndEnabled;

	internal Func<int> Frame = () => Time.frameCount;

	internal Func<PlayerSlot, bool> Grounded = (PlayerSlot p) => p.Hero.cState.onGround;

	internal Func<WeakWalkGraph, LocalSession, PlayerSlot, Func<bool>, IWeakWalker> Walk = (WeakWalkGraph g, LocalSession s, PlayerSlot p, Func<bool> current) => g.Create(s, p, current);

	internal Action<PlayerSlot> Halt = (PlayerSlot p) =>
	{
		Vector2 linearVelocity = p.Hero.Body.linearVelocity;
		linearVelocity.x = 0f;
		p.Hero.Body.linearVelocity = linearVelocity;
	};

	internal Func<PlayerSlot, object, bool> SourceFree = (PlayerSlot p, object token) => !p.Hero.IsStunned && !p.Hero.cState.recoiling && !p.Hero.cState.isInCutsceneMovement && !p.Hero.cState.transitioning && !p.Hero.cState.hazardDeath && !p.Hero.cState.hazardRespawning && !p.Hero.IsBlocked(HeroLockStates.ControlLocked) && !ForeignBlocker(p, token);

	internal Func<PlayerSlot, object, bool> Obstructed = (PlayerSlot p, object token) => p.Hero.IsStunned || p.Hero.cState.recoiling || p.Hero.controlReqlinquished || p.Hero.cState.isInCutsceneMovement || p.Hero.cState.transitioning || p.Hero.cState.hazardDeath || p.Hero.cState.hazardRespawning || p.Hero.IsBlocked(HeroLockStates.ControlLocked) || ForeignBlocker(p, token);

	internal Func<PlayerSlot, object, bool> Compatible = (PlayerSlot p, object token) =>
	{
		if (p.Suspended || p.Hero.IsStunned || p.Hero.cState.recoiling || !p.Hero.acceptingInput || p.Hero.controlReqlinquished || p.Hero.cState.isInCutsceneMovement || p.Hero.cState.transitioning || p.Hero.cState.hazardDeath || p.Hero.cState.hazardRespawning || p.Hero.IsBlocked(HeroLockStates.ControlLocked) || p.Data.atBench || p.Data.isInventoryOpen || !Animation.Get(p.Hero).controlEnabled)
		{
			return false;
		}
		LocalSession active = LocalSession.Active;
		if (active != null && (active.Recovery.Active(p) || active.Rescue.IsGhost(p) || active.Transports.Has(p)))
		{
			return false;
		}
		foreach (object item in Blockers.Get(p.Hero))
		{
			if (item != token && item != null && (!(item is UnityEngine.Object obj) || (bool)obj))
			{
				return false;
			}
		}
		return true;
	};

	internal Action<PlayerSlot, object> Add = (PlayerSlot p, object t) =>
	{
		p.Hero.AddInputBlocker(t);
	};

	internal Action<PlayerSlot, object> Remove = (PlayerSlot p, object t) =>
	{
		p.Hero.RemoveInputBlocker(t);
	};

	internal Func<PlayerSlot, tk2dSpriteAnimator> Sprite = (PlayerSlot p) => p.Hero.GetComponent<tk2dSpriteAnimator>();

	internal Func<tk2dSpriteAnimator, bool> SpriteAlive = (tk2dSpriteAnimator a) => a;

	internal Func<PlayerSlot, string, tk2dSpriteAnimationClip> Clip = (PlayerSlot p, string n) => Animation.Get(p.Hero).GetClip(n);

	internal Action<PlayerSlot> Stop = (PlayerSlot p) =>
	{
		p.Hero.StopAnimationControl();
	};

	internal Func<PlayerSlot, int> Version = (PlayerSlot p) => p.Hero.AnimationControlVersion;

	internal Func<PlayerSlot, int> Control = (PlayerSlot p) => (LocalSession.Active?.Context.Current != p) ? p.ControlVersion : HeroController.ControlVersion;

	internal Action<PlayerSlot, int> Resume = (PlayerSlot p, int v) =>
	{
		p.Hero.StartAnimationControl(v);
	};

	internal Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip> Play = (tk2dSpriteAnimator a, tk2dSpriteAnimationClip c) =>
	{
		a.Play(c);
	};

	private static bool ForeignBlocker(PlayerSlot p, object token)
	{
		foreach (object item in Blockers.Get(p.Hero))
		{
			if (item != token && item != null && (!(item is UnityEngine.Object obj) || (bool)obj))
			{
				return true;
			}
		}
		return false;
	}
}
