using System;
using System.Collections.Generic;
using System.Reflection;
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

	private static PlayerSlot? replayFollower;

	// During a replay, references into the owner's Hornet are read as the follower's equivalent (the
	// guest-context remap only maps from P1, so a P2-held script replayed for P1 needs this).
	internal static UnityEngine.Object? MapReplayReference(UnityEngine.Object? value)
	{
		Run? current = run;
		PlayerSlot? follower = replayFollower;
		if (replaying == 0 || current == null || follower == null || !value)
		{
			return value;
		}
		return ActorReferences.Between(value, current.Owner, follower) ?? value;
	}

	internal static bool Active => run != null;

	// owner: the Hornet the script holds (any player; everyone else follows).
	// relinquishing: called from the RelinquishControl prefix, before the owner is actually held.
	internal static void Begin(LocalSession s, Fsm? fsm, string why, bool relinquishing = false, PlayerSlot? owner = null)
	{
		if (!s.Bound || fsm == null || !fsm.GameObject || Replaying)
		{
			return;
		}
		if (ShadowScripts.Enabled(s))
		{
			ShadowScripts.Begin(s, fsm, owner ?? s.Primary, why, relinquishing);
			return;
		}
		if (run != null && run.Fsm == fsm)
		{
			return;
		}
		PlayerSlot primary = owner ?? s.Primary;
		if (!s.IsCurrent(primary) || !primary.Hero || (!relinquishing && !primary.Hero.controlReqlinquished) || primary.Data == null || primary.Data.atBench)
		{
			return;
		}
		string name = fsm.GameObject.name + "/" + fsm.Name;
		if (fsm.Name.IndexOf("Bench", StringComparison.OrdinalIgnoreCase) >= 0 || fsm.GameObject.name.IndexOf("Bench", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			return;
		}
		// Weakness scripts are shared by SharedWeakness when it runs one; otherwise (it often does not
		// engage, e.g. the Bonetown arrival stumble held only P1) mirror them like any other script.
		if (SceneHeroBindings.WeakRoot(fsm) != null && SharedWeakness.Active(s))
		{
			s.ReportFlow("sequence", "not mirroring weakness script " + name + " (SharedWeakness is running it)", primary.Index + 1);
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
		s.ReportFlow("sequence", "mirroring scripted sequence " + name + " state=" + fsm.ActiveStateName + " held=P" + (primary.Index + 1) + " (" + why + ")", primary.Index + 1);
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
			End("held player regained control");
			return;
		}
		else if (Time.unscaledTime - current.Since > 1f)
		{
			End("held player was never held");
			return;
		}
		if (current.Owner.Data != null && current.Owner.Data.atBench)
		{
			End("held player is resting at a bench");
			return;
		}
		if (SharedWeakness.Active(s))
		{
			End("a shared weakness run started");
			return;
		}
		foreach (PlayerSlot slot in s.Slots)
		{
			if (slot != current.Owner && !current.Followers.Contains(slot) && Eligible(s, slot, current.Owner))
			{
				Enroll(current, slot);
			}
		}
		PrimaryInputMirror.MergeFollowers(s, current.Owner, current.Followers);
	}

	private static bool Eligible(LocalSession s, PlayerSlot p, PlayerSlot? owner = null)
	{
		if (p != (owner ?? run?.Owner) && p.Requested && p.Ready && !p.Initializing && s.IsCurrent(p) && (bool)p.Hero && !p.Down && !p.Hero.cState.dead)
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
				// Same object in the follower's hierarchy: P1's main sprite -> follower's main sprite,
				// P1's attached bind-effect animator -> follower's bind-effect animator.
				tk2dSpriteAnimator? animator2 = ActorReferences.Between(animator, current.Owner, follower) as tk2dSpriteAnimator;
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
			object?[] values = Snapshot(__instance);
			replaying++;
			try
			{
				replayFollower = follower;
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
				Restore(__instance, values);
				replaying--;
			}
		}
		current.Session.ReportFlow("sequence", "mirrored " + text + " in state " + __instance.Fsm?.ActiveStateName + " to " + current.Followers.Count + " follower(s)");
	}

	private static readonly Dictionary<Type, FieldInfo[]> fieldCache = new Dictionary<Type, FieldInfo[]>();

	// Per replayed action: each follower's copy of the action's fields after its OnEnter, so its OnExit
	// (e.g. ActivateGameObject resetOnExit) can be replayed against the follower's own objects.
	private static readonly Dictionary<FsmStateAction, Dictionary<PlayerSlot, object?[]>> followerStates = new Dictionary<FsmStateAction, Dictionary<PlayerSlot, object?[]>>();

	private static FieldInfo[] Fields(Type type)
	{
		if (fieldCache.TryGetValue(type, out FieldInfo[] value))
		{
			return value;
		}
		List<FieldInfo> list = new List<FieldInfo>();
		Type? type2 = type;
		while (type2 != null && type2 != typeof(object))
		{
			list.AddRange(type2.GetFields(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
			type2 = type2.BaseType;
		}
		value = list.ToArray();
		fieldCache[type] = value;
		return value;
	}

	private static object?[] Snapshot(FsmStateAction action)
	{
		FieldInfo[] array = Fields(action.GetType());
		object?[] array2 = new object[array.Length];
		for (int i = 0; i < array.Length; i++)
		{
			array2[i] = array[i].GetValue(action);
		}
		return array2;
	}

	private static void Restore(FsmStateAction action, object?[] values)
	{
		FieldInfo[] array = Fields(action.GetType());
		for (int i = 0; i < array.Length && i < values.Length; i++)
		{
			if (!array[i].IsInitOnly)
			{
				array[i].SetValue(action, values[i]);
			}
		}
	}

	private static readonly string[] GenericVerbs = new string[12] { "Activate", "Set", "Enable", "Disable", "Play", "Stop", "Flip", "Spawn", "Show", "Hide", "Reset", "Start" };

	private static readonly string[] GenericNever = new string[16] { "Tk2d", "Get", "Wait", "Watch", "Check", "Compare", "Test", "Event", "Audio", "Sound", "Position", "Velocity", "Move", "Translate", "Camera", "Scene" };

	private static object? GenericTarget(Fsm fsm, FsmStateAction action)
	{
		foreach (FieldInfo fieldInfo in Fields(action.GetType()))
		{
			if (fieldInfo.DeclaringType == typeof(FsmStateAction))
			{
				continue;
			}
			object? value = fieldInfo.GetValue(action);
			if (value is FsmOwnerDefault ownerDefault)
			{
				return fsm.GetOwnerDefaultTarget(ownerDefault);
			}
			if (value is FsmGameObject fsmGameObject && (fieldInfo.Name == "gameObject" || fieldInfo.Name == "target" || fieldInfo.Name == "targetObject"))
			{
				return fsmGameObject.Value;
			}
		}
		return null;
	}

	// Instant "do something to this object" actions aimed into P1's Hornet hierarchy (activate the bind
	// effect child, toggle a renderer, start particles...). Excludes clips (mirrored separately),
	// readers, waits, event senders/tests, audio, camera and anything that moves the body. Only actions
	// P1 already finished are repeated, so a replay's Finish() is a no-op for the state.
	private static string? GenericMirrorable(Run current, FsmStateAction action)
	{
		if (!action.Enabled || !action.Entered || !action.Finished || action is CallMethodProper || action is HeroControllerMethods || action is SendMessage || action is SendEvent || action is SendEventByName)
		{
			return null;
		}
		string name = action.GetType().Name;
		bool flag = false;
		foreach (string value in GenericVerbs)
		{
			if (name.StartsWith(value, StringComparison.Ordinal))
			{
				flag = true;
				break;
			}
		}
		if (!flag)
		{
			return null;
		}
		foreach (string value2 in GenericNever)
		{
			if (name.IndexOf(value2, StringComparison.Ordinal) >= 0)
			{
				return null;
			}
		}
		foreach (FieldInfo fieldInfo in Fields(action.GetType()))
		{
			if (fieldInfo.DeclaringType == typeof(FsmStateAction))
			{
				continue;
			}
			object? value3 = fieldInfo.GetValue(action);
			if (value3 is FsmEvent || (fieldInfo.Name.StartsWith("store", StringComparison.OrdinalIgnoreCase) && value3 is NamedVariable namedVariable && !namedVariable.IsNone))
			{
				return null;
			}
		}
		object? obj = GenericTarget(action.Fsm, action);
		if (obj == null || current.Session.Resolve(obj) != current.Owner)
		{
			return null;
		}
		return name + " on " + ((obj is UnityEngine.Object o) ? o.name : "?");
	}

	// FsmState.OnEnter postfix: repeat this state's instant Hornet-targeted actions for each follower.
	internal static void StateEntered(FsmState __instance)
	{
		Run? current = run;
		if (current == null || Replaying || current.Followers.Count == 0 || LocalSession.Active != current.Session || !InSequence(current, __instance.Fsm))
		{
			return;
		}
		foreach (FsmStateAction action in __instance.Actions ?? Array.Empty<FsmStateAction>())
		{
			string? text;
			try
			{
				text = GenericMirrorable(current, action);
			}
			catch (Exception)
			{
				text = null;
			}
			if (text == null)
			{
				continue;
			}
			foreach (PlayerSlot follower in new List<PlayerSlot>(current.Followers))
			{
				if (!Eligible(current.Session, follower))
				{
					continue;
				}
				object?[] values = Snapshot(action);
				replaying++;
				try
				{
					replayFollower = follower;
					using (current.Session.Context.Enter(follower))
					{
						action.OnEnter();
					}
					if (!followerStates.TryGetValue(action, out Dictionary<PlayerSlot, object?[]> value))
					{
						value = (followerStates[action] = new Dictionary<PlayerSlot, object?[]>());
					}
					value[follower] = Snapshot(action);
					current.Mirrored++;
				}
				catch (Exception ex)
				{
					current.Session.ReportFlow("sequence", "WARNING mirroring " + text + " (state " + __instance.Name + ") failed: " + ex.GetBaseException().Message, follower.Index + 1);
				}
				finally
				{
					Restore(action, values);
					replaying--;
				}
			}
			current.Session.ReportFlow("sequence", "mirrored " + text + " in state " + __instance.Name);
		}
	}

	// FsmState.OnExit prefix: replay OnExit for followers' copies of actions mirrored on entry.
	internal static void StateExiting(FsmState __instance)
	{
		if (followerStates.Count == 0 || Replaying)
		{
			return;
		}
		LocalSession? active = LocalSession.Active;
		foreach (FsmStateAction action in __instance.Actions ?? Array.Empty<FsmStateAction>())
		{
			if (!followerStates.TryGetValue(action, out Dictionary<PlayerSlot, object?[]> value))
			{
				continue;
			}
			followerStates.Remove(action);
			if (active == null || !action.Entered)
			{
				continue;
			}
			foreach (KeyValuePair<PlayerSlot, object?[]> item in value)
			{
				if (!active.IsCurrent(item.Key) || !item.Key.Hero)
				{
					continue;
				}
				object?[] values = Snapshot(action);
				replaying++;
				try
				{
					Restore(action, item.Value);
					replayFollower = item.Key;
					using (active.Context.Enter(item.Key))
					{
						action.OnExit();
					}
				}
				catch (Exception ex)
				{
					active.ReportFlow("sequence", "WARNING follower exit of " + action.GetType().Name + " (state " + __instance.Name + ") failed: " + ex.GetBaseException().Message, item.Key.Index + 1);
				}
				finally
				{
					Restore(action, values);
					replaying--;
				}
			}
		}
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
		followerStates.Clear();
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
