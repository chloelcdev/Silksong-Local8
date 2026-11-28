using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace Local8.Silksong.Native;

// Scripted sequences (scene FSMs that take P1's control: Tut_01's lying-down intro and bind, boss
// roars, ...) were written for one Hornet. While such a script holds P1, every other Hornet becomes a
// follower: it is held too, put into P1's current pose, and repeats what the script does *to P1's
// Hornet* — animation clips, HeroController method calls and FSM events sent to the hero. Anything the
// script does to the world (effects, audio, camera, spawns, scene changes) still happens once.
// Followers' gameplay input is merged into P1's actions for the duration, so whoever presses the
// prompted button (e.g. Bind) advances the script for everyone.
//
// Not mirrored: weakness scripts (SharedWeakness has its own sharing), NPC/bench interactions, and
// scripts holding a player other than P1.
internal static class SequenceMirror
{
	private sealed class Run
	{
		internal LocalSession Session;

		internal Fsm Fsm;

		internal string Name;

		internal PlayerSlot Owner;

		internal readonly HashSet<PlayerSlot> Followers = new HashSet<PlayerSlot>();

		internal float Since;

		internal int Mirrored;

		internal bool HeldSeen;

		internal Run(LocalSession session, Fsm fsm, PlayerSlot owner)
		{
			Session = session;
			Fsm = fsm;
			Owner = owner;
			Name = (fsm.GameObject ? fsm.GameObject.name : "?") + "/" + fsm.Name;
			Since = Time.unscaledTime;
		}
	}

	private static Run? run;

	private static int replaying;

	private static float lastSkipLog = -100f;

	private static readonly FieldAccess.InstanceField<HeroControllerMethods, HeroController> MethodHero = FieldAccess.Instance<HeroControllerMethods, HeroController>("heroController");

	private static readonly FieldAccess.InstanceField<HeroControllerMethods, bool> MethodHasHero = FieldAccess.Instance<HeroControllerMethods, bool>("hasHero");

	// Methods that change the world or the shared purse must not run once per Hornet.
	private static readonly string[] Unsafe = new string[8] { "Geo", "Currency", "Rosar", "Shard", "Collect", "Money", "Respawn", "Save" };

	private static readonly HashSet<HeroControllerMethods.Method> HeroMethods = new HashSet<HeroControllerMethods.Method>
	{
		HeroControllerMethods.Method.SetAllowNailChargingWhileRelinquished,
		HeroControllerMethods.Method.RelinquishControlNotVelocity,
		HeroControllerMethods.Method.StopAnimationControl,
		HeroControllerMethods.Method.FlipSprite,
		HeroControllerMethods.Method.StartAnimationControlToIdle,
		HeroControllerMethods.Method.RegainControl,
		HeroControllerMethods.Method.RelinquishControl,
		HeroControllerMethods.Method.SetAllowRecoilWhileRelinquished,
		HeroControllerMethods.Method.ResetGravity,
		HeroControllerMethods.Method.AffectedByGravity,
		HeroControllerMethods.Method.StartAnimationControl,
		HeroControllerMethods.Method.SetSilkRegenBlocked,
		HeroControllerMethods.Method.StopPlayingAudio,
		HeroControllerMethods.Method.CancelAttack,
		HeroControllerMethods.Method.RefreshAnimationEvents,
		HeroControllerMethods.Method.CancelQueuedBounces,
		HeroControllerMethods.Method.ForceClampTerminalVelocity,
		HeroControllerMethods.Method.PlayIdle,
		HeroControllerMethods.Method.StartAnimationControlToIdleForcePlay
	};

	// True while a follower is replaying an action: scoping/ownership hooks must leave context alone.
	internal static bool Replaying => replaying > 0;

	internal static bool Active => run != null;

	// relinquishing: called from the RelinquishControl prefix, before P1 is actually held.
	internal static void Begin(LocalSession s, Fsm? fsm, string why, bool relinquishing = false)
	{
		if (!s.Bound || fsm == null || !fsm.GameObject || Replaying)
		{
			return;
		}
		if (run != null && run.Fsm == fsm)
		{
			return;
		}
		PlayerSlot primary = s.Primary;
		if (!primary.Hero || (!relinquishing && !primary.Hero.controlReqlinquished) || primary.Data == null || primary.Data.atBench)
		{
			return;
		}
		string name = fsm.GameObject.name + "/" + fsm.Name;
		if (fsm.Name.IndexOf("Bench", StringComparison.OrdinalIgnoreCase) >= 0 || fsm.GameObject.name.IndexOf("Bench", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			return;
		}
		if (SceneHeroBindings.WeakRoot(fsm) != null)
		{
			s.ReportFlow("sequence", "not mirroring weakness script " + name + " (shared by SharedWeakness)", 1);
			return;
		}
		if (run != null)
		{
			End("replaced by " + name);
		}
		if (!ActorFsmOwnership.TryOwner(s, fsm, out PlayerSlot _))
		{
			ActorFsmOwnership.BindScene(s, primary, fsm);
		}
		run = new Run(s, fsm, primary);
		s.ReportFlow("sequence", "mirroring scripted sequence " + name + " state=" + fsm.ActiveStateName + " (" + why + ")", 1);
		Tick(s);
	}

	internal static void Tick(LocalSession s)
	{
		Run? current = run;
		if (current == null)
		{
			return;
		}
		if (current.Session != s || !s.Bound || !s.IsCurrent(current.Owner) || !current.Owner.Hero)
		{
			End("session or owner changed");
			return;
		}
		if (!current.Fsm.GameObject || !current.Fsm.GameObject.activeInHierarchy || current.Fsm.Finished)
		{
			End("script ended");
			return;
		}
		if (current.Owner.Hero.controlReqlinquished)
		{
			current.HeldSeen = true;
		}
		else if (current.HeldSeen)
		{
			End("P1 regained control");
			return;
		}
		else if (Time.unscaledTime - current.Since > 1f)
		{
			End("P1 was never held");
			return;
		}
		if (current.Owner.Data != null && current.Owner.Data.atBench)
		{
			End("P1 is resting at a bench");
			return;
		}
		if (SharedWeakness.Active(s))
		{
			End("a shared weakness run started");
			return;
		}
		foreach (PlayerSlot slot in s.Slots)
		{
			if (slot != current.Owner && !current.Followers.Contains(slot) && Eligible(s, slot))
			{
				Enroll(current, slot);
			}
		}
		PrimaryInputMirror.MergeFollowers(s, current.Owner, current.Followers);
	}

	private static bool Eligible(LocalSession s, PlayerSlot p)
	{
		if (p.Index != 0 && p.Requested && p.Ready && !p.Initializing && s.IsCurrent(p) && (bool)p.Hero && !p.Down && !p.Hero.cState.dead)
		{
			return p.Error.Length == 0;
		}
		return false;
	}

	private static tk2dSpriteAnimator? Animator(PlayerSlot p)
	{
		if (!p.Hero)
		{
			return null;
		}
		return p.Hero.GetComponent<tk2dSpriteAnimator>();
	}

	private static void Enroll(Run current, PlayerSlot follower)
	{
		LocalSession session = current.Session;
		replaying++;
		try
		{
			using (session.Context.Enter(follower))
			{
				HeroController hero = follower.Hero;
				if (!hero.controlReqlinquished)
				{
					hero.RelinquishControl();
				}
				hero.StopAnimationControl();
				Vector2 linearVelocity = hero.Body.linearVelocity;
				linearVelocity.x = 0f;
				hero.Body.linearVelocity = linearVelocity;
				if (current.Owner.Hero.cState.facingRight != hero.cState.facingRight)
				{
					if (current.Owner.Hero.cState.facingRight)
					{
						hero.FaceRight();
					}
					else
					{
						hero.FaceLeft();
					}
				}
				tk2dSpriteAnimator? animator = Animator(current.Owner);
				tk2dSpriteAnimator? animator2 = Animator(follower);
				tk2dSpriteAnimationClip? clip = (((object)animator == null) ? null : animator.CurrentClip);
				if ((object)animator2 != null && clip != null)
				{
					tk2dSpriteAnimationClip clipByName = animator2.GetClipByName(clip.name);
					if (clipByName != null)
					{
						animator2.PlayFromFrame(clipByName, Mathf.Max(0, animator.CurrentFrame));
					}
				}
			}
			current.Followers.Add(follower);
			session.ReportFlow("sequence", "following " + current.Name + " in pose " + (Animator(current.Owner)?.CurrentClip?.name ?? "?"), follower.Index + 1);
		}
		catch (Exception ex)
		{
			current.Followers.Add(follower);
			session.ReportFlow("sequence", "WARNING could not enroll follower: " + ex.GetBaseException().Message, follower.Index + 1);
		}
		finally
		{
			replaying--;
		}
	}

	private static bool InSequence(Run current, Fsm? fsm)
	{
		int num = 0;
		while (fsm != null && num++ < 64)
		{
			if (fsm == current.Fsm)
			{
				return true;
			}
			fsm = fsm.Host;
		}
		return false;
	}

	// tk2dSpriteAnimator.Play(clip) postfix: a clip the script plays on P1's Hornet plays on followers too.
	internal static void Played(LocalSession s, tk2dSpriteAnimator animator, tk2dSpriteAnimationClip? clip)
	{
		Run? current = run;
		if (current == null || Replaying || clip == null || current.Session != s || current.Followers.Count == 0 || s.Resolve(animator) != current.Owner)
		{
			return;
		}
		// The executing-FSM tracker is not always populated inside tk2d play actions, so a clip on P1's
		// Hornet also counts as the script's when P1's own animation control is off (the script is
		// driving the sprite). Clips from P1's HeroAnimationController are never mirrored.
		Fsm? machine = FsmOrigins.ExecutingMachine;
		HeroAnimationController? heroAnimation = current.Owner.Hero.GetComponent<HeroAnimationController>();
		bool flag = InSequence(current, machine) || ((object)heroAnimation != null && !heroAnimation.controlEnabled && (machine == null || !machine.GameObject || s.Resolve(machine.GameObject) == null));
		if (!flag)
		{
			if (Time.unscaledTime - lastSkipLog > 2f)
			{
				lastSkipLog = Time.unscaledTime;
				s.ReportFlow("sequence", "not mirroring clip " + clip.name + " on P1 (from " + ((machine == null) ? "no FSM" : (machine.GameObject?.name + "/" + machine.Name)) + ", animation control " + (((object)heroAnimation != null && heroAnimation.controlEnabled) ? "on" : "off") + ")", 1);
			}
			return;
		}
		replaying++;
		try
		{
			foreach (PlayerSlot follower in current.Followers)
			{
				tk2dSpriteAnimator? animator2 = Animator(follower);
				tk2dSpriteAnimationClip? clipByName = (((object)animator2 == null) ? null : animator2.GetClipByName(clip.name));
				if (clipByName != null)
				{
					animator2.Play(clipByName);
				}
			}
			current.Mirrored++;
			s.ReportFlow("sequence", "mirrored clip " + clip.name + " to " + current.Followers.Count + " follower(s)");
		}
		catch (Exception ex)
		{
			s.ReportFlow("sequence", "WARNING mirroring clip " + clip.name + " failed: " + ex.GetBaseException().Message);
		}
		finally
		{
			replaying--;
		}
	}

	private static bool SafeName(string? name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return false;
		}
		foreach (string value in Unsafe)
		{
			if (name.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0)
			{
				return false;
			}
		}
		return true;
	}

	private static GameObject? OwnerDefault(Fsm fsm, FsmOwnerDefault? target)
	{
		if (target == null)
		{
			return null;
		}
		return fsm.GetOwnerDefaultTarget(target);
	}

	// Describes the action when it acts on the owner's Hornet and is safe to repeat per follower.
	private static string? Mirrorable(Run current, FsmStateAction action)
	{
		LocalSession session = current.Session;
		Fsm fsm = action.Fsm;
		switch (action)
		{
		case HeroControllerMethods heroControllerMethods:
			if ((heroControllerMethods.everyFrame?.Value ?? false) || !HeroMethods.Contains(heroControllerMethods.method))
			{
				return null;
			}
			if (session.Resolve(MethodHero.Get(heroControllerMethods) ?? HeroController.UnsafeInstance) != current.Owner)
			{
				return null;
			}
			return "hero " + heroControllerMethods.method;
		case CallMethodProper callMethodProper:
			if (callMethodProper.EveryFrame || (callMethodProper.storeResult != null && !callMethodProper.storeResult.IsNone) || !SafeName(callMethodProper.methodName?.Value))
			{
				return null;
			}
			if (session.Resolve(OwnerDefault(fsm, callMethodProper.gameObject)) != current.Owner)
			{
				return null;
			}
			return "call " + callMethodProper.behaviour?.Value + "." + callMethodProper.methodName?.Value;
		case SendMessage sendMessage:
			if (!SafeName(sendMessage.functionCall?.FunctionName) || session.Resolve(OwnerDefault(fsm, sendMessage.gameObject)) != current.Owner)
			{
				return null;
			}
			return "message " + sendMessage.functionCall?.FunctionName;
		case SendEvent sendEvent:
			if (sendEvent.everyFrame || (sendEvent.delay != null && sendEvent.delay.Value > 0f) || !HeroTarget(current, fsm, sendEvent.eventTarget))
			{
				return null;
			}
			return "event " + sendEvent.sendEvent?.Name;
		case SendEventByName sendEventByName:
			if (sendEventByName.everyFrame || (sendEventByName.delay != null && sendEventByName.delay.Value > 0f) || !HeroTarget(current, fsm, sendEventByName.eventTarget))
			{
				return null;
			}
			return "event " + sendEventByName.sendEvent?.Value;
		default:
			return null;
		}
	}

	private static bool HeroTarget(Run current, Fsm fsm, FsmEventTarget? target)
	{
		if (target == null || (target.target != FsmEventTarget.EventTarget.GameObject && target.target != FsmEventTarget.EventTarget.GameObjectFSM))
		{
			return false;
		}
		return current.Session.Resolve(OwnerDefault(fsm, target.gameObject)) == current.Owner;
	}

	// OnEnter postfix for CallMethodProper, HeroControllerMethods, SendMessage, SendEvent, SendEventByName.
	internal static void ActionPostfix(FsmStateAction __instance)
	{
		Run? current = run;
		if (current == null || Replaying || current.Followers.Count == 0 || LocalSession.Active != current.Session || !InSequence(current, __instance.Fsm))
		{
			return;
		}
		string? text;
		try
		{
			text = Mirrorable(current, __instance);
		}
		catch (Exception ex)
		{
			current.Session.ReportFlow("sequence", "WARNING could not inspect " + __instance.GetType().Name + ": " + ex.GetBaseException().Message);
			return;
		}
		if (text == null)
		{
			return;
		}
		foreach (PlayerSlot follower in new List<PlayerSlot>(current.Followers))
		{
			if (!Eligible(current.Session, follower))
			{
				continue;
			}
			replaying++;
			try
			{
				using (current.Session.Context.Enter(follower))
				{
					if (__instance is HeroControllerMethods instance)
					{
						HeroController value = MethodHero.Get(instance);
						bool value2 = MethodHasHero.Get(instance);
						MethodHero.Set(instance, follower.Hero);
						MethodHasHero.Set(instance, value: true);
						try
						{
							__instance.OnEnter();
						}
						finally
						{
							MethodHero.Set(instance, value);
							MethodHasHero.Set(instance, value2);
						}
					}
					else
					{
						__instance.OnEnter();
					}
				}
				current.Mirrored++;
			}
			catch (Exception ex2)
			{
				current.Session.ReportFlow("sequence", "WARNING mirroring " + text + " (state " + __instance.Fsm?.ActiveStateName + ") failed: " + ex2.GetBaseException().Message, follower.Index + 1);
			}
			finally
			{
				replaying--;
			}
		}
		current.Session.ReportFlow("sequence", "mirrored " + text + " in state " + __instance.Fsm?.ActiveStateName + " to " + current.Followers.Count + " follower(s)");
	}

	internal static void End(string reason)
	{
		Run? current = run;
		run = null;
		if (current == null)
		{
			return;
		}
		LocalSession session = current.Session;
		PrimaryInputMirror.MergeFollowers(session, current.Owner, null);
		foreach (PlayerSlot follower in current.Followers)
		{
			if (!session.Bound || !session.IsCurrent(follower) || !follower.Hero)
			{
				continue;
			}
			try
			{
				using (session.Context.Enter(follower))
				{
					if (follower.Hero.controlReqlinquished)
					{
						follower.Hero.RegainControl();
					}
					follower.Hero.StartAnimationControlToIdle();
				}
			}
			catch (Exception ex)
			{
				session.ReportFlow("sequence", "WARNING could not release follower: " + ex.GetBaseException().Message, follower.Index + 1);
			}
		}
		session.ReportFlow("sequence", "sequence mirroring ended for " + current.Name + " after " + (Time.unscaledTime - current.Since).ToString("0.0") + " s (" + reason + "); followers=" + current.Followers.Count + " mirrored actions=" + current.Mirrored, 1);
	}

	internal static void Clear()
	{
		Run? current = run;
		if (current != null)
		{
			try
			{
				PrimaryInputMirror.MergeFollowers(current.Session, current.Owner, null);
			}
			catch (Exception)
			{
			}
		}
		run = null;
		replaying = 0;
	}
}
