using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HutongGames.PlayMaker;
using Local8.Silksong.Core;
using UnityEngine;
using UnityEngine.Events;

namespace Local8.Silksong.Native;

internal sealed class TransitionLifetimes
{
	internal sealed class Activation
	{
		internal readonly TransitionLifetimes Owner;

		internal readonly TransitionPoint Gate;

		internal readonly PlayerSlot Player;

		internal readonly SharedWeakness.Run? WeakEvent;

		internal readonly ActorPreparation Identity;

		internal bool Closed;

		internal bool Handoff;

		internal bool ControlTracked;

		internal bool ControlOwned;

		internal bool AnimationOwned;

		internal bool WalkingOwned;

		internal bool OldWalking;

		internal bool PauseOwned;

		internal bool InvincibleOwned;

		internal bool OldPause;

		internal bool OldInvincible;

		internal bool FlagsFinished;

		internal readonly bool Watch;

		internal float WaitingToStart;

		internal Action? CompleteScene;

		internal int ControlVersion;

		internal int AnimationVersion;

		internal GateRoutine? Routine;

		internal DoorFade? Fade;

		internal SourceRestore? Source;

		internal bool DeferredFade;

		internal readonly HashSet<GateRoutine> Animations = new HashSet<GateRoutine>();

		internal Activation(TransitionLifetimes owner, TransitionPoint gate, PlayerSlot player, bool watch)
		{
			Owner = owner;
			Gate = gate;
			Player = player;
			Watch = watch;
			WeakEvent = owner.s.Transitions?.WeakHandoff(gate, player) ?? SharedWeakness.Authored(owner.s, player);
			Identity = new ActorPreparation(owner.s, player);
			ControlVersion = HeroController.ControlVersion;
		}
	}

	private sealed class WorldState
	{
		internal Activation? Current;

		internal long Version;
	}

	private sealed class Interrupted : Exception
	{
		internal Interrupted(string reason)
			: base(reason)
		{
		}
	}

	internal sealed class Scope : IDisposable
	{
		private readonly Activation? actor;

		private readonly Activation? previous;

		private readonly NativeContext.Lease lease;

		private readonly bool disabling;

		private bool disposed;

		internal Scope(Activation? actor, bool disabling = false)
		{
			this.actor = actor;
			this.disabling = disabling;
			previous = executing;
			executing = actor;
			try
			{
				lease = ((actor != null && IdentityCurrent(actor)) ? actor.Owner.s.Context.Enter(actor.Player) : default(NativeContext.Lease));
			}
			catch
			{
				executing = previous;
				throw;
			}
		}

		public void Dispose()
		{
			if (disposed)
			{
				return;
			}
			disposed = true;
			try
			{
				if (disabling && actor != null && Latest(actor))
				{
					actor.Closed = true;
					actor.Routine?.Dispose();
					if (actor.Routine == null || actor.Routine.Released)
					{
						actor.Owner.Finish(actor);
					}
				}
			}
			finally
			{
				try
				{
					lease.Dispose();
				}
				finally
				{
					executing = previous;
				}
			}
		}
	}

	internal sealed class GateRoutine : ITransportRoutine, IEnumerator, IDisposable
	{
		private readonly Activation actor;

		private readonly IEnumerator native;

		private readonly ActorPreparation identity;

		private bool disposed;

		private bool stepping;

		private bool pending;

		private object? current;

		private GateRoutine? child;

		private readonly bool root;

		internal bool Released { get; private set; }

		public object? Current => current;

		internal GateRoutine(Activation actor, IEnumerator native, bool root = true)
		{
			this.actor = actor;
			this.native = native;
			this.root = root;
			identity = new ActorPreparation(actor.Owner.s, actor.Player);
		}

		public bool MoveNext()
		{
			if (disposed)
			{
				return false;
			}
			if (!Current(actor) || !identity.Current || actor.Player.Down || actor.Player.Hero.cState.hazardDeath)
			{
				Dispose();
				return false;
			}
			using (new Scope(actor))
			{
				stepping = true;
				Exception ex = null;
				try
				{
					if (actor.ControlTracked)
					{
						Require(actor, actor.Player.Hero);
					}
					if (actor.AnimationOwned && actor.Player.Hero.AnimationControlVersion != actor.AnimationVersion)
					{
						throw new Interrupted("callback target changed");
					}
					child?.Dispose();
					child = null;
					if (!native.MoveNext())
					{
						Dispose();
						return false;
					}
					if (disposed)
					{
						return false;
					}
					current = native.Current;
					if (current is IEnumerator enumerator && !(enumerator is ITransportRoutine) && !(enumerator is OwnedRoutine) && !(enumerator is WorldRoutine))
					{
						current = (child = new GateRoutine(actor, enumerator, root: false));
					}
					return true;
				}
				catch (Interrupted interrupted)
				{
					actor.Owner.s.ReportFlow("exit", "door routine interrupted destination=" + actor.Gate.targetScene + "/" + actor.Gate.entryPoint + " reason=" + interrupted.Message, actor.Player.Index + 1);
					actor.Closed = true;
					Dispose();
					return false;
				}
				catch (Exception ex2)
				{
					ex = ex2;
					actor.Closed = true;
					Dispose();
					throw;
				}
				finally
				{
					stepping = false;
					if (pending)
					{
						try
						{
							Release();
						}
						catch (Exception cleanup)
						{
							if (ex != null)
							{
								throw RoutineErrors.Join("Door step and cleanup failed.", ex, cleanup);
							}
							throw;
						}
					}
				}
			}
		}

		public void Reset()
		{
			throw new NotSupportedException();
		}

		public void Dispose()
		{
			if (!disposed)
			{
				disposed = true;
				pending = true;
				current = null;
				if (!stepping)
				{
					Release();
				}
			}
		}

		private void Release()
		{
			if (!pending)
			{
				return;
			}
			pending = false;
			Released = true;
			RoutineErrors routineErrors = default;
			if (root)
			{
				try
				{
					actor.Owner.FinishAnimations(actor);
				}
				catch (Exception error)
				{
					routineErrors.Add(error);
				}
			}
			else
			{
				actor.Animations.Remove(this);
			}
			try
			{
				child?.Dispose();
			}
			catch (Exception error2)
			{
				routineErrors.Add(error2);
			}
			child = null;
			if (identity.Current && IdentityCurrent(actor))
			{
				using (new Scope(actor))
				{
					try
					{
						(native as IDisposable)?.Dispose();
					}
					catch (Exception error3)
					{
						routineErrors.Add(error3);
					}
					if (root)
					{
						try
						{
							if (!actor.Handoff)
							{
								actor.Closed = true;
							}
							actor.Owner.Finish(actor);
						}
						catch (Exception error4)
						{
							routineErrors.Add(error4);
						}
					}
				}
			}
			else if (root)
			{
				try
				{
					actor.Closed = true;
					actor.Owner.ReleaseBlocker(actor);
					actor.Owner.FinishFade(actor);
				}
				catch (Exception error5)
				{
					routineErrors.Add(error5);
				}
			}
			routineErrors.Throw("Door coroutine cleanup failed.");
		}
	}

	private enum FadeDirection
	{
		Unknown,
		Visible,
		Hidden
	}

	private sealed class FadeState
	{
		internal FadeDirection Direction;

		internal DoorFade? Owner;
	}

	internal sealed class DoorFade
	{
		internal readonly PlayMakerFSM Target;

		internal readonly Fsm Fsm;

		internal long WorldVersion;

		internal readonly bool WasVisible;

		internal bool Claimed;

		internal bool Seen;

		internal DoorFade(Activation a, PlayMakerFSM target, Fsm fsm, bool visible)
		{
			Target = target;
			Fsm = fsm;
			WasVisible = visible;
			WorldVersion = worlds.GetValue(a.Owner.s.Manager, (GameManager _) => new WorldState()).Version;
		}
	}

	private sealed class SourceVersion
	{
		internal long Value;
	}

	internal sealed class SourceRestore
	{
		internal readonly bool Disabled;

		internal readonly bool Queueing;

		internal readonly long Version;

		internal SourceRestore(bool disabled, bool queueing, long version)
		{
			Disabled = disabled;
			Queueing = queueing;
			Version = version;
		}
	}

	private static readonly FieldAccess.InstanceField<TransitionPointDoorAnim, TransitionPoint> AnimationGate = FieldAccess.Instance<TransitionPointDoorAnim, TransitionPoint>("transitionPoint");

	[ThreadStatic]
	private static Activation? eventOrigin;

	private static readonly ConditionalWeakTable<TransitionPoint, Activation> gates = new ConditionalWeakTable<TransitionPoint, Activation>();

	private static readonly ConditionalWeakTable<GameManager, WorldState> worlds = new ConditionalWeakTable<GameManager, WorldState>();

	private readonly ConditionalWeakTable<Fsm, Activation> readers = new ConditionalWeakTable<Fsm, Activation>();

	private readonly HashSet<Activation> active = new HashSet<Activation>();

	private readonly LocalSession s;

	private readonly TransitionControlBackend engine;

	[ThreadStatic]
	private static Activation? executing;

	private static readonly FieldAccess.InstanceField<TransitionPoint, bool> Ignored = FieldAccess.Instance<TransitionPoint, bool>("ignoredInput");

	private static readonly FieldAccess.InstanceField<TransitionPoint, bool> Activated = FieldAccess.Instance<TransitionPoint, bool>("activated");

	private static readonly FieldAccess.InstanceField<InteractableBase, bool> CheckVersion = FieldAccess.Instance<InteractableBase, bool>("checkControlVersion");

	private static readonly FieldAccess.InstanceField<InteractableBase, int> Expected = FieldAccess.Instance<InteractableBase, int>("expectedControlVersion");

	private static readonly FieldAccess.InstanceField<HeroController, bool> Accepting = FieldAccess.Instance<HeroController, bool>("acceptingInput");

	private static readonly ConditionalWeakTable<Fsm, FadeState> fades = new ConditionalWeakTable<Fsm, FadeState>();

	[ThreadStatic]
	private static DoorFade? sendingFade;

	private static readonly ConditionalWeakTable<InteractableBase, SourceVersion> sourceVersions = new ConditionalWeakTable<InteractableBase, SourceVersion>();

	private static readonly FieldAccess.InstanceField<InteractableBase, bool> SourceDisabled = FieldAccess.Instance<InteractableBase, bool>("<IsDisabled>k__BackingField");

	private static readonly FieldAccess.InstanceField<InteractableBase, bool> SourceQueueing = FieldAccess.Instance<InteractableBase, bool>("isQueueing");

	internal static Scope EnterAnimation(TransitionPointDoorAnim source)
	{
		return Enter(AnimationGate.Get(source));
	}

	internal static IEnumerator WrapAnimation(TransitionPointDoorAnim source, IEnumerator native)
	{
		TransitionPoint key = AnimationGate.Get(source);
		if (!gates.TryGetValue(key, out Activation value))
		{
			return native;
		}
		if (!Current(value))
		{
			return PartyDeath.Empty();
		}
		Require(value, value.Player.Hero);
		GateRoutine gateRoutine = new GateRoutine(value, native, root: false);
		value.Animations.Add(gateRoutine);
		return gateRoutine;
	}

	private void FinishAnimations(Activation a)
	{
		RoutineErrors routineErrors = default;
		GateRoutine[] array = a.Animations.ToArray();
		foreach (GateRoutine gateRoutine in array)
		{
			try
			{
				gateRoutine.Dispose();
			}
			catch (Exception error)
			{
				routineErrors.Add(error);
			}
		}
		routineErrors.Throw("Door animation cleanup failed.");
	}

	internal static Activation? CinematicOrigin()
	{
		if (eventOrigin != null && Current(eventOrigin))
		{
			return eventOrigin;
		}
		LocalSession localSession = LocalSession.Active;
		if (localSession == null)
		{
			return null;
		}
		Fsm executingFsm = FsmExecutionStack.ExecutingFsm;
		if (localSession?.Transitions?.Lifetimes.readers != null && executingFsm != null && localSession.Transitions.Lifetimes.readers.TryGetValue(executingFsm, out Activation value) && Current(value))
		{
			return value;
		}
		return null;
	}

	internal static bool CinematicOwnerCurrent(Activation a, LocalSession session)
	{
		if (a.Owner.s == session)
		{
			return Current(a);
		}
		return false;
	}

	internal static void InvokeEnterEvent(UnityEvent callback)
	{
		Activation activation = executing;
		if (activation == null)
		{
			callback.Invoke();
			return;
		}
		Require(activation, activation.Player.Hero);
		Activation activation2 = eventOrigin;
		eventOrigin = activation;
		try
		{
			activation.Owner.engine.InvokeEnter(callback);
		}
		finally
		{
			eventOrigin = activation2;
		}
		Require(activation, activation.Player.Hero);
	}

	internal Exception? FinishContact(Activation a, Exception? error)
	{
		if (a.Handoff || a.Routine != null)
		{
			return error;
		}
		a.Closed = true;
		active.Remove(a);
		try
		{
			Finish(a);
		}
		catch (Exception ex)
		{
			return (error == null) ? ex : RoutineErrors.Join("Contact exit cleanup failed.", error, ex);
		}
		if (error is Interrupted)
		{
			s.ReportFlow("exit", "contact interrupted at " + a.Gate.targetScene + "/" + a.Gate.entryPoint + " reason=" + error.Message, a.Player.Index + 1);
			return null;
		}
		return error;
	}

	internal TransitionLifetimes(LocalSession s, TransitionControlBackend? engine = null)
	{
		this.s = s;
		this.engine = engine ?? new TransitionControlBackend();
	}

	private static bool IdentityCurrent(Activation a)
	{
		if (a.Identity.Current)
		{
			return LocalSession.Active == a.Owner.s;
		}
		return false;
	}

	private static bool Latest(Activation a)
	{
		if (gates.TryGetValue(a.Gate, out Activation value))
		{
			return a == value;
		}
		return false;
	}

	private static bool Current(Activation a)
	{
		if (IdentityCurrent(a) && Latest(a))
		{
			return !a.Closed;
		}
		return false;
	}

	private static bool WorldCurrent(Activation a)
	{
		if (a.Handoff && worlds.TryGetValue(a.Owner.s.Manager, out WorldState value))
		{
			return value.Current == a;
		}
		return false;
	}

	internal Activation? Begin(TransitionPoint gate, PlayerSlot player, bool watch = false)
	{
		if (s.Context.IsTargetSelection || !s.IsCurrent(player) || !player.Requested || !player.Ready)
		{
			return null;
		}
		if (gates.TryGetValue(gate, out Activation value) && value.Owner == this && Current(value) && value.Player == player)
		{
			return value;
		}
		using (s.Context.Enter(player))
		{
			Activation activation = new Activation(this, gate, player, watch);
			gates.Remove(gate);
			gates.Add(gate, activation);
			active.Add(activation);
			return activation;
		}
	}

	internal static bool Known(TransitionPoint gate)
	{
		Activation value;
		return gates.TryGetValue(gate, out value);
	}

	internal static bool MayRelease(HeroController hero, TransitionPoint gate)
	{
		if (gates.TryGetValue(gate, out Activation value) && IdentityCurrent(value) && Latest(value) && (object)hero == value.Player.Hero)
		{
			return HeroController.ControlVersion == value.ControlVersion;
		}
		return false;
	}

	internal bool KnownReader(object target)
	{
		if (target is Fsm key)
		{
			Activation value;
			return readers.TryGetValue(key, out value);
		}
		return false;
	}

	internal bool TerminalReader(object target)
	{
		if (target is Fsm key && readers.TryGetValue(key, out Activation value) && value.Owner == this && IdentityCurrent(value) && Latest(value))
		{
			return WorldCurrent(value);
		}
		return false;
	}

	internal PlayerSlot? For(object target)
	{
		Activation value = null;
		if (target is TransitionPoint key)
		{
			gates.TryGetValue(key, out value);
		}
		else if (target is Fsm key2)
		{
			readers.TryGetValue(key2, out value);
		}
		if (value == null || value.Owner != this || !IdentityCurrent(value) || !Latest(value) || (value.Closed && !WorldCurrent(value)))
		{
			return null;
		}
		return value.Player;
	}

	internal static Scope Enter(TransitionPoint gate, bool disabling = false)
	{
		gates.TryGetValue(gate, out Activation value);
		return new Scope(value, disabling);
	}

	internal static HeroController? CleanupHero(TransitionPoint gate)
	{
		if (!gates.TryGetValue(gate, out Activation value))
		{
			return HeroController.instance;
		}
		if (!Current(value) || value.Handoff || value.Owner.s.Manager.IsInSceneTransition || value.Player.Down || value.Player.Hero.cState.dead || value.Player.Hero.cState.hazardDeath || value.Player.Hero.cState.transitioning || HeroController.ControlVersion != value.ControlVersion)
		{
			return null;
		}
		return value.Player.Hero;
	}

	internal static void IgnoredInput(HeroController hero)
	{
		Activation activation = executing;
		if (activation == null)
		{
			hero.IgnoreInput();
			return;
		}
		Require(activation, hero);
		activation.Owner.engine.Ignore(hero);
		Require(activation, hero);
	}

	private static void Require(Activation a, HeroController hero)
	{
		if (!Current(a) || (object)hero != a.Player.Hero)
		{
			throw new Interrupted("initiator changed");
		}
		if (HeroController.ControlVersion != a.ControlVersion)
		{
			throw new Interrupted("initiator control changed");
		}
		if (!a.Handoff)
		{
			PartySequences sequences = a.Owner.s.Sequences;
			if (sequences != null && sequences.OthersBlockExit(a.Player, a))
			{
				throw new Interrupted("another sequence owns travel");
			}
		}
	}

	private static void Claim(Activation a, Action operation)
	{
		Require(a, a.Player.Hero);
		int num = a.ControlVersion + 1;
		bool controlOwned = a.ControlOwned || (!a.ControlTracked && !a.Player.Hero.controlReqlinquished && Accepting.Get(a.Player.Hero));
		try
		{
			operation();
		}
		finally
		{
			if (IdentityCurrent(a) && Latest(a) && HeroController.ControlVersion == num)
			{
				a.ControlTracked = true;
				a.ControlOwned = controlOwned;
				a.ControlVersion = num;
				if (Current(a))
				{
					CheckVersion.Set(a.Gate, value: true);
					Expected.Set(a.Gate, num);
				}
			}
		}
		Require(a, a.Player.Hero);
	}

	internal static void Disable(InteractableBase source)
	{
		Activation a = executing;
		if (a == null)
		{
			new TransitionControlBackend().Disable(source);
			return;
		}
		if ((object)source != a.Gate)
		{
			throw new Interrupted("callback target changed");
		}
		Claim(a, () =>
		{
			a.Owner.engine.Disable(source);
		});
	}

	internal static void Relinquish(HeroController hero)
	{
		Activation a = executing;
		if (a == null)
		{
			hero.RelinquishControl();
			return;
		}
		Require(a, hero);
		Claim(a, () =>
		{
			a.Owner.engine.Relinquish(hero);
		});
	}

	internal static void StopAnimation(HeroController hero)
	{
		Activation activation = executing;
		if (activation == null)
		{
			hero.StopAnimationControl();
			return;
		}
		Require(activation, hero);
		int animationControlVersion = hero.AnimationControlVersion;
		bool flag = activation.Owner.engine.Animated(hero);
		activation.Owner.engine.Stop(hero);
		activation.AnimationOwned = flag || (activation.AnimationOwned && activation.AnimationVersion == animationControlVersion);
		activation.AnimationVersion = animationControlVersion + 1;
		Require(activation, hero);
	}

	internal static void StartAnimation(HeroController hero)
	{
		Activation activation = executing;
		if (activation == null)
		{
			hero.StartAnimationControl();
			return;
		}
		Require(activation, hero);
		if (activation.AnimationOwned && hero.AnimationControlVersion == activation.AnimationVersion)
		{
			activation.Owner.engine.Start(hero, activation.AnimationVersion);
		}
	}

	internal static void Walking(HeroController hero, bool value)
	{
		Activation activation = executing;
		if (activation == null)
		{
			hero.ForceWalkingSound = value;
			return;
		}
		Require(activation, hero);
		if (!activation.WalkingOwned)
		{
			activation.OldWalking = activation.Owner.engine.Walking(hero);
			activation.WalkingOwned = true;
		}
		activation.Owner.engine.Walk(hero, value);
	}

	internal static void Pause(PlayerData data, bool value)
	{
		Activation activation = executing;
		if (activation == null)
		{
			data.disablePause = value;
			return;
		}
		Require(activation, activation.Player.Hero);
		if (data != activation.Player.Data)
		{
			throw new Interrupted("callback target changed");
		}
		if (!activation.PauseOwned)
		{
			activation.OldPause = data.disablePause;
			activation.PauseOwned = true;
		}
		data.disablePause = value;
	}

	internal static void Invincible(PlayerData data, bool value)
	{
		Activation activation = executing;
		if (activation == null)
		{
			data.isInvincible = value;
			return;
		}
		Require(activation, activation.Player.Hero);
		if (data != activation.Player.Data)
		{
			throw new Interrupted("callback target changed");
		}
		if (!activation.InvincibleOwned)
		{
			activation.OldInvincible = data.isInvincible;
			activation.InvincibleOwned = true;
		}
		data.isInvincible = value;
	}

	private void FinishControls(Activation a)
	{
		if (a.FlagsFinished || !IdentityCurrent(a) || !Latest(a) || (a.Handoff && !a.Closed))
		{
			ReleaseBlocker(a);
			return;
		}
		a.FlagsFinished = true;
		HeroController hero = a.Player.Hero;
		bool num = a.ControlTracked && HeroController.ControlVersion == a.ControlVersion;
		RoutineErrors routineErrors = default;
		if (num && !engine.Locked(hero))
		{
			if (a.PauseOwned && a.Player.Data.disablePause)
			{
				a.Player.Data.disablePause = a.OldPause;
			}
			if (a.InvincibleOwned && a.Player.Data.isInvincible)
			{
				a.Player.Data.isInvincible = a.OldInvincible;
			}
			if (!a.Handoff && !a.Player.Down && !hero.cState.dead && !hero.cState.hazardDeath && !hero.cState.transitioning)
			{
				if (a.AnimationOwned && hero.AnimationControlVersion == a.AnimationVersion)
				{
					try
					{
						engine.Start(hero, a.AnimationVersion);
					}
					catch (Exception error)
					{
						routineErrors.Add(error);
					}
				}
				if (a.WalkingOwned && (!a.AnimationOwned || hero.AnimationControlVersion == a.AnimationVersion))
				{
					try
					{
						engine.Walk(hero, a.OldWalking);
					}
					catch (Exception error2)
					{
						routineErrors.Add(error2);
					}
				}
				if (a.ControlOwned && IdentityCurrent(a) && Latest(a) && HeroController.ControlVersion == a.ControlVersion && !engine.Locked(hero))
				{
					try
					{
						CheckVersion.Set(a.Gate, value: true);
						Expected.Set(a.Gate, a.ControlVersion);
						engine.Enable(a.Gate);
						if (hero.controlReqlinquished && IdentityCurrent(a) && Latest(a) && HeroController.ControlVersion == a.ControlVersion && !a.Handoff && !a.Player.Down && !hero.cState.dead && !hero.cState.hazardDeath && !hero.cState.transitioning && !engine.Departing(s.Manager) && !engine.Locked(hero) && (object)engine.Blocker() == null)
						{
							engine.Regain(hero);
						}
					}
					catch (Exception error3)
					{
						routineErrors.Add(error3);
					}
				}
			}
		}
		if (IdentityCurrent(a) && Latest(a))
		{
			if ((object)engine.Blocker() == a.Gate)
			{
				try
				{
					engine.SetBlocker(null);
				}
				catch (Exception error4)
				{
					routineErrors.Add(error4);
				}
			}
			if (!a.Handoff)
			{
				Activated.Set(a.Gate, value: false);
				Ignored.Set(a.Gate, value: false);
			}
		}
		routineErrors.Throw("Door control cleanup failed.");
	}

	private void Finish(Activation a)
	{
		RoutineErrors routineErrors = default;
		try
		{
			FinishAnimations(a);
		}
		catch (Exception error)
		{
			routineErrors.Add(error);
		}
		try
		{
			FinishSource(a);
		}
		catch (Exception error2)
		{
			routineErrors.Add(error2);
		}
		try
		{
			FinishControls(a);
		}
		catch (Exception error3)
		{
			routineErrors.Add(error3);
		}
		try
		{
			FinishFade(a);
		}
		catch (Exception error4)
		{
			routineErrors.Add(error4);
		}
		routineErrors.Throw("Door activation cleanup failed.");
	}

	private void ReleaseBlocker(Activation a)
	{
		if (LocalSession.Active == s && Latest(a) && (a.Closed || !a.Identity.Current) && (object)engine.Blocker() == a.Gate)
		{
			engine.SetBlocker(null);
		}
	}

	internal static bool BeginWorld(GameManager manager)
	{
		WorldState value = worlds.GetValue(manager, (GameManager _) => new WorldState());
		Activation activation = executing;
		if (activation != null && (object)activation.Owner.s.Manager == manager)
		{
			if (Current(activation) && HeroController.ControlVersion == activation.ControlVersion)
			{
				PartySequences sequences = activation.Owner.s.Sequences;
				if (sequences == null || !sequences.OthersBlockExit(activation.Player, activation))
				{
					goto IL_0083;
				}
			}
			return false;
		}
		goto IL_0083;
		IL_0083:
		value.Version++;
		value.Current = ((activation != null && Current(activation) && (object)activation.Owner.s.Manager == manager) ? activation : null);
		if (value.Current != null)
		{
			value.Current.Handoff = true;
		}
		return true;
	}

	internal static void RejectUnstartedWorld(GameManager manager)
	{
		Activation activation = executing;
		if (activation != null && activation.Watch && (object)activation.Owner.s.Manager == manager && WorldCurrent(activation) && !activation.Owner.engine.Departing(manager))
		{
			WorldState value = worlds.GetValue(manager, (GameManager _) => new WorldState());
			activation.Handoff = false;
			value.Current = null;
			DoorFade fade = activation.Fade;
			if (fade != null && fade.WorldVersion == value.Version - 1)
			{
				fade.WorldVersion = value.Version;
			}
		}
	}

	internal static Action Completion(Action callback)
	{
		Activation a = executing;
		if (a == null)
		{
			return callback;
		}
		bool invoked = false;
		return () =>
		{
			if (invoked || !(a.Handoff ? WorldCurrent(a) : Current(a)))
			{
				return;
			}
			invoked = true;
			using (new Scope(a))
			{
				callback();
			}
		};
	}

	internal static void Subscribe(EventBase source, Action callback)
	{
		Action action = Completion(callback);
		source.ReceivedEvent += action;
		Activation activation = executing;
		if (activation != null && activation.Watch)
		{
			activation.CompleteScene = action;
		}
	}

	internal static Func<bool> GuardSceneReadiness(Func<bool> ready)
	{
		Activation a = executing;
		if (a != null && a.Watch)
		{
			Action complete = a.CompleteScene;
			if (complete != null)
			{
				float elapsed = 0f;
				bool retried = false;
				return () =>
				{
					if (ready())
					{
						return true;
					}
					if (retried || !WorldCurrent(a) || LocalSession.Active != a.Owner.s)
					{
						return false;
					}
					float num = a.Owner.engine.ReadinessDelta();
					if (PartyMath.Finite(num) && num > 0f)
					{
						elapsed += num;
					}
					if (elapsed < 25f)
					{
						return false;
					}
					retried = true;
					a.Owner.s.ReportFlow("exit", "door completion timed out destination=" + a.Gate.targetScene + "/" + a.Gate.entryPoint, a.Player.Index + 1);
					complete();
					return ready();
				};
			}
		}
		return ready;
	}

	internal static void ResetExited(HeroController hero)
	{
		Activation activation = executing;
		if (activation == null || (IdentityCurrent(activation) && Latest(activation) && (Current(activation) || WorldCurrent(activation)) && (object)hero == activation.Player.Hero && HeroController.ControlVersion == activation.ControlVersion))
		{
			hero.ResetSceneExitedStates();
		}
	}

	internal static void Send(GameObject target, string name, bool children)
	{
		Activation activation = executing;
		if (activation != null && Current(activation))
		{
			foreach (Fsm item in activation.Owner.engine.Readers(target, children))
			{
				activation.Owner.readers.Remove(item);
				activation.Owner.readers.Add(item, activation);
			}
		}
		if (activation != null)
		{
			activation.Owner.engine.Send(target, name, children);
		}
		else
		{
			FSMUtility.SendEventToGameObject(target, name, children);
		}
	}

	internal IEnumerator Wrap(TransitionPoint gate, IEnumerator native)
	{
		if (!gates.TryGetValue(gate, out Activation value))
		{
			return native;
		}
		if (value.Owner != this || !Current(value))
		{
			return PartyDeath.Empty();
		}
		return value.Routine = new GateRoutine(value, native);
	}

	internal void Retire(PlayerSlot p)
	{
		RoutineErrors routineErrors = default;
		Activation[] array = active.Where((Activation a) => a.Player == p).ToArray();
		foreach (Activation activation in array)
		{
			activation.Closed = true;
			active.Remove(activation);
			try
			{
				using (new Scope(activation))
				{
					activation.Routine?.Dispose();
					if (activation.Routine == null || activation.Routine.Released)
					{
						Finish(activation);
					}
				}
			}
			catch (Exception error)
			{
				routineErrors.Add(error);
			}
		}
		routineErrors.Throw("Door activation retirement failed.");
	}

	internal void Clear()
	{
		RoutineErrors routineErrors = default;
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot p in slots)
		{
			try
			{
				Retire(p);
			}
			catch (Exception error)
			{
				routineErrors.Add(error);
			}
		}
		routineErrors.Throw("Door activations cleanup failed.");
	}

	internal void AbortUnstarted(Activation? a)
	{
		if (a != null && !a.Handoff && Latest(a))
		{
			Close(a);
		}
	}

	private void Close(Activation a)
	{
		a.Closed = true;
		active.Remove(a);
		using (new Scope(a))
		{
			a.Routine?.Dispose();
			if (a.Routine == null || a.Routine.Released)
			{
				Finish(a);
			}
		}
	}

	internal void Tick(float delta = 0f)
	{
		if (active.Count == 0)
		{
			return;
		}
		RoutineErrors routineErrors = default;
		Activation[] array = active.ToArray();
		foreach (Activation activation in array)
		{
			bool num = activation.Closed || !IdentityCurrent(activation) || !Latest(activation) || activation.Player.Down || activation.Player.Hero.cState.hazardDeath || (!activation.Handoff && (s.Sequences?.OthersBlockExit(activation.Player, activation) ?? false));
			bool flag = false;
			if (!num && activation.Watch && !activation.Handoff && delta > 0f && PartyMath.Finite(delta) && !engine.Departing(s.Manager))
			{
				activation.WaitingToStart += delta;
				flag = activation.WaitingToStart >= 15f;
			}
			if (num || flag)
			{
				try
				{
					Close(activation);
				}
				catch (Exception error)
				{
					routineErrors.Add(error);
				}
				if (flag)
				{
					s.Transitions.ExitFailed("door never handed off to the scene loader destination=" + activation.Gate.targetScene + "/" + activation.Gate.entryPoint);
				}
			}
		}
		routineErrors.Throw("Door activation tick cleanup failed.");
	}

	internal static void Stop(TransitionPoint gate)
	{
		if (!gates.TryGetValue(gate, out Activation value) || !Latest(value))
		{
			return;
		}
		using (new Scope(value))
		{
			value.Closed = true;
			value.Routine?.Dispose();
			if (value.Routine == null || value.Routine.Released)
			{
				value.Owner.Finish(value);
			}
		}
	}

	internal static void ObserveFade(Fsm target, FsmEvent? received)
	{
		string text = received?.Name;
		if (string.IsNullOrEmpty(text) || text == "FINISHED")
		{
			return;
		}
		bool flag = text == "SCENE FADE IN";
		bool flag2 = ((text == "SCENE FADE OUT" || text == "SCENE FADE OUT INSTANT") ? true : false);
		bool flag3 = flag2;
		if (!fades.TryGetValue(target, out FadeState value))
		{
			if (!flag && !flag3)
			{
				return;
			}
			value = fades.GetValue(target, (Fsm _) => new FadeState());
		}
		value.Direction = (flag ? FadeDirection.Visible : (flag3 ? FadeDirection.Hidden : FadeDirection.Unknown));
		DoorFade doorFade = sendingFade;
		if (flag3 && text == "SCENE FADE OUT" && doorFade != null && !doorFade.Seen && doorFade.Fsm == target)
		{
			doorFade.Seen = true;
			doorFade.Claimed = true;
			value.Owner = doorFade;
		}
		else
		{
			value.Owner = null;
		}
	}

	internal static void ObserveFadeState(Fsm target)
	{
		if (fades.TryGetValue(target, out FadeState value))
		{
			value.Owner = null;
			value.Direction = FadeDirection.Unknown;
		}
	}

	internal static void SceneFade(PlayMakerFSM target, string name)
	{
		Activation activation = executing;
		if (activation == null)
		{
			target.SendEvent(name);
			return;
		}
		Require(activation, activation.Player.Hero);
		Fsm fsm = activation.Owner.engine.FadeTarget(target);
		Require(activation, activation.Player.Hero);
		bool flag = fades.TryGetValue(fsm, out FadeState value) && value.Direction == FadeDirection.Visible;
		if (name == "SCENE FADE OUT" && !flag)
		{
			activation.DeferredFade = true;
			return;
		}
		DoorFade doorFade = (activation.Fade = new DoorFade(activation, target, fsm, flag));
		DoorFade doorFade2 = sendingFade;
		sendingFade = doorFade;
		try
		{
			activation.Owner.engine.FadeEvent(target, name);
		}
		finally
		{
			sendingFade = doorFade2;
		}
		Require(activation, activation.Player.Hero);
	}

	internal static void PrepareScene(ref bool fadeOut)
	{
		Activation activation = executing;
		if (activation != null)
		{
			Require(activation, activation.Player.Hero);
			if (activation.DeferredFade)
			{
				fadeOut = true;
			}
		}
	}

	private void FinishFade(Activation a)
	{
		DoorFade fade = a.Fade;
		a.Fade = null;
		if (fade != null && fade.Claimed && fade.WasVisible && !a.Handoff && Latest(a) && LocalSession.Active == s && worlds.TryGetValue(s.Manager, out WorldState value) && value.Version == fade.WorldVersion && !engine.Departing(s.Manager))
		{
			PartySequences sequences = s.Sequences;
			if ((sequences == null || !sequences.SharedCinematic) && fades.TryGetValue(fade.Fsm, out FadeState value2) && value2.Owner == fade && engine.FadeAlive(fade.Target))
			{
				value2.Owner = null;
				engine.FadeEvent(fade.Target, "SCENE FADE IN");
			}
		}
	}

	internal static void SourceChanged(InteractableBase target)
	{
		if (sourceVersions.TryGetValue(target, out SourceVersion value))
		{
			value.Value++;
		}
	}

	internal static void Deactivate(InteractableBase source, bool queueing)
	{
		Activation activation = executing;
		if (activation == null)
		{
			new TransitionControlBackend().DeactivateSource(source, queueing);
			return;
		}
		Require(activation, activation.Player.Hero);
		if ((object)source != activation.Gate)
		{
			throw new Interrupted("source changed");
		}
		SourceVersion value = sourceVersions.GetValue(source, (InteractableBase _) => new SourceVersion());
		long num = value.Value + 2;
		bool disabled = SourceDisabled.Get(source);
		bool queueing2 = SourceQueueing.Get(source);
		try
		{
			activation.Owner.engine.DeactivateSource(source, queueing);
		}
		finally
		{
			if (Latest(activation) && value.Value == num && !queueing && SourceDisabled.Get(source) && !SourceQueueing.Get(source))
			{
				activation.Source = new SourceRestore(disabled, queueing2, num);
			}
		}
		Require(activation, activation.Player.Hero);
	}

	private void FinishSource(Activation a)
	{
		SourceRestore source = a.Source;
		a.Source = null;
		if (source != null && !a.Handoff && IdentityCurrent(a) && Latest(a) && a.ControlTracked && HeroController.ControlVersion == a.ControlVersion && !engine.Locked(a.Player.Hero) && !engine.Departing(s.Manager) && sourceVersions.TryGetValue(a.Gate, out SourceVersion value) && value.Value == source.Version && SourceDisabled.Get(a.Gate) && !SourceQueueing.Get(a.Gate))
		{
			SourceDisabled.Set(a.Gate, source.Disabled);
			SourceQueueing.Set(a.Gate, source.Queueing);
			value.Value++;
		}
	}
}
