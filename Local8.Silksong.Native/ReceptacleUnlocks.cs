using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using GlobalEnums;
using UnityEngine;

namespace Local8.Silksong.Native;

internal static class ReceptacleUnlocks
{
	internal sealed class Backend
	{
		internal Func<UnityEngine.Object, bool> Alive = (UnityEngine.Object o) => o;

		internal Func<UnityEngine.Object, bool> Active = (UnityEngine.Object o) => (bool)o && o is Component component && component.gameObject.activeInHierarchy;

		internal Func<IEnumerator, bool> Step = (IEnumerator r) => r.MoveNext();

		internal Func<LocalSession, IEnumerator, Coroutine> Schedule = (LocalSession s, IEnumerator r) => s.Manager.StartCoroutine(r);

		internal Func<ItemReceptacle, bool> CanPay = (ItemReceptacle o) => (bool)Required.Get(o) && Required.Get(o).CollectedAmount >= RequiredCount.Get(o);

		internal Func<HeroController, bool> Animated = (HeroController h) => h.HasAnimationControl;

		internal Func<HeroController, bool> Locked = (HeroController h) => h.HeroLockState != HeroLockStates.None;

		internal Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip> Play = (tk2dSpriteAnimator a, tk2dSpriteAnimationClip c) =>
		{
			a.Play(c);
		};

		internal Action<HeroController> Stop = (HeroController h) =>
		{
			h.StopAnimationControl();
		};

		internal Action<HeroController, int> Start = (HeroController h, int v) =>
		{
			h.StartAnimationControl(v);
		};

		internal Func<InteractableBase?> Blocker = () => InteractManager.BlockingInteractable;

		internal Action<InteractableBase?> SetBlocker = (InteractableBase? o) =>
		{
			InteractManager.BlockingInteractable = o;
		};

		internal Action<HeroController> Regain = (HeroController h) =>
		{
			h.RegainControl(allowInput: false);
		};

		internal Action<InteractableBase> Enable = FieldAccess.OpenMethod<Action<InteractableBase>>(typeof(InteractableBase), "EnableInteraction", Array.Empty<Type>());
	}

	private sealed class World
	{
		internal readonly HashSet<Run> Runs = new HashSet<Run>();

		internal Backend Engine = new Backend();

		internal long Epoch;
	}

	private sealed class AnimationChild : IEnumerator, IDisposable
	{
		private readonly Run owner;

		private readonly IEnumerator inner;

		public object? Current => inner.Current;

		internal AnimationChild(Run r, IEnumerator inner)
		{
			owner = r;
			this.inner = inner;
		}

		public bool MoveNext()
		{
			if (owner.MayAnimate)
			{
				return inner.MoveNext();
			}
			return false;
		}

		public void Reset()
		{
			throw new NotSupportedException();
		}

		public void Dispose()
		{
			(inner as IDisposable)?.Dispose();
		}
	}

	private sealed class Run : IEnumerator, IDisposable
	{
		internal readonly LocalSession Session;

		internal readonly World World;

		internal readonly ItemReceptacle Source;

		internal readonly PlayerSlot Player;

		internal readonly ActorPreparation Identity;

		internal readonly object token;

		private readonly IEnumerator native;

		private readonly long epoch;

		private readonly int control;

		private readonly int observedControl;

		internal readonly bool initiallyAnimated;

		private readonly bool controlOwned;

		internal OwnedRoutine? Outer;

		internal OwnedRoutine? ChildRoutine;

		internal bool Closed;

		internal bool FinalEvent;

		internal bool AnimationTaken;

		internal int AnimationVersion;

		private bool done;

		private bool stepping;

		private bool closing;

		internal bool sourceReleased;

		internal bool AnimationRestored;

		internal bool Available => Session.InteractionRouting.Available(Player);

		private bool BodyCurrent
		{
			get
			{
				if (LocalSession.Active == Session && epoch == World.Epoch && Identity.Current && World.Engine.Alive(Player.Hero))
				{
					return World.Engine.Alive(Source);
				}
				return false;
			}
		}

		internal bool MayAnimate
		{
			get
			{
				if (BodyCurrent && !Player.Down && !Player.Hero.cState.dead && !World.Engine.Locked(Player.Hero) && AnimationTaken && Player.Hero.AnimationControlVersion == AnimationVersion)
				{
					return HeroController.ControlVersion == observedControl;
				}
				return false;
			}
		}

		public object? CurrentYield => native.Current;

		public object? Current => CurrentYield;

		internal Run(LocalSession s, World w, ItemReceptacle source, PlayerSlot p, object token, IEnumerator native)
		{
			Session = s;
			World = w;
			Source = source;
			Player = p;
			this.token = token;
			this.native = native;
			Identity = new ActorPreparation(s, p);
			epoch = w.Epoch;
			observedControl = HeroController.ControlVersion;
			control = (Check.Get(source) ? Version.Get(source) : (HeroController.ControlVersion - 1));
			controlOwned = Check.Get(source) && control == observedControl && (object)w.Engine.Blocker() == source;
			initiallyAnimated = w.Engine.Animated(p.Hero) || ReceptaclePrompts.CanTransferTalk(s, source, p);
			AnimationVersion = p.Hero.AnimationControlVersion;
			Check.Set(source, value: true);
			Version.Set(source, control);
		}

		internal void RestoreAnimation()
		{
			if (!AnimationRestored && Identity.Current && LocalSession.Active == Session && World.Engine.Alive(Player.Hero) && !Player.Down && !Player.Hero.cState.dead && !World.Engine.Locked(Player.Hero) && AnimationTaken && Player.Hero.AnimationControlVersion == AnimationVersion && HeroController.ControlVersion == observedControl)
			{
				World.Engine.Start(Player.Hero, AnimationVersion);
				AnimationRestored = true;
			}
		}

		internal void EnableSource()
		{
			if (!sourceReleased && BodyCurrent && Session.InteractionRouting.Token(Source) == token)
			{
				sourceReleased = true;
				bool flag = !Player.Down && !Player.Hero.cState.dead && !World.Engine.Locked(Player.Hero) && initiallyAnimated && Player.Hero.AnimationControlVersion == AnimationVersion;
				Check.Set(Source, value: true);
				Version.Set(Source, flag ? control : (HeroController.ControlVersion - 1));
				World.Engine.Enable(Source);
			}
		}

		private bool Advance()
		{
			FinalEvent = (int)State.GetValue(native) >= 7;
			return World.Engine.Step(native);
		}

		public bool MoveNext()
		{
			if (Closed)
			{
				return false;
			}
			if (!BodyCurrent || !Available || (!sourceReleased && (HeroController.ControlVersion != observedControl || (!AnimationRestored && Player.Hero.AnimationControlVersion != AnimationVersion))) || ((int)State.GetValue(native) == 1 && !World.Engine.CanPay(Source)))
			{
				Dispose();
				return false;
			}
			using (Session.Context.Enter(Player))
			{
				stepping = true;
				try
				{
					bool flag = Advance();
					if (!flag)
					{
						done = true;
					}
					return flag;
				}
				catch
				{
					done = true;
					throw;
				}
				finally
				{
					stepping = false;
				}
			}
		}

		public void Reset()
		{
			throw new NotSupportedException();
		}

		public void Dispose()
		{
			if (Closed || closing || stepping)
			{
				return;
			}
			closing = true;
			try
			{
				using (Identity.Current ? Session.Context.Enter(Player) : default(NativeContext.Lease))
				{
					ChildRoutine?.Dispose();
					ChildRoutine = null;
					if (!done && BodyCurrent && Activated.Get(Source))
					{
						int num = (int)State.GetValue(native);
						if ((uint)(num - 2) <= 1u)
						{
							State.SetValue(native, 3);
						}
						if (num >= 2)
						{
							for (int i = 0; i < 6; i++)
							{
								if (!BodyCurrent)
								{
									break;
								}
								if (!Advance())
								{
									done = true;
									break;
								}
							}
							if (!done && BodyCurrent)
							{
								throw new InvalidOperationException("El footer nativo de entrega cambió su contrato.");
							}
						}
					}
					if (Identity.Current)
					{
						RestoreAnimation();
						EnableSource();
						if (!World.Engine.Alive(Source) && controlOwned && initiallyAnimated && Player.Hero.controlReqlinquished && !Player.Down && !Player.Hero.cState.dead && !World.Engine.Locked(Player.Hero) && HeroController.ControlVersion == control && Player.Hero.AnimationControlVersion == AnimationVersion)
						{
							InteractableBase interactableBase = World.Engine.Blocker();
							if ((object)interactableBase == null || (object)interactableBase == Source)
							{
								if ((object)interactableBase == Source)
								{
									World.Engine.SetBlocker(null);
								}
								World.Engine.Regain(Player.Hero);
							}
						}
					}
					Session.Trace?.Record("interaction", "item-unlock finish paid=" + Activated.Get(Source) + " completed=" + done + " worldCurrent=" + (epoch == World.Epoch) + " bodyCurrent=" + Identity.Current, Player.Index + 1);
				}
			}
			finally
			{
				Closed = true;
				World.Runs.Remove(this);
				(native as IDisposable)?.Dispose();
				if (Identity.Current && Session.InteractionRouting.Token(Source) == token)
				{
					Session.InteractionRouting.Complete(Source);
				}
			}
		}
	}

	private static readonly ConditionalWeakTable<LocalSession, World> Worlds = new ConditionalWeakTable<LocalSession, World>();

	private static readonly ConditionalWeakTable<IEnumerator, Run> Iterators = new ConditionalWeakTable<IEnumerator, Run>();

	private static readonly ConditionalWeakTable<OwnedRoutine, Run> Outers = new ConditionalWeakTable<OwnedRoutine, Run>();

	private static readonly ConditionalWeakTable<ItemReceptacle, Run> LastOwners = new ConditionalWeakTable<ItemReceptacle, Run>();

	internal static readonly Type NativeType = typeof(ItemReceptacle).GetNestedTypes(BindingFlags.NonPublic).Single((Type t) => t.Name.StartsWith("<UnlockSequence>", StringComparison.Ordinal));

	private static readonly FieldInfo NativeSource = FieldAccess.Field(NativeType, "<>4__this");

	private static readonly FieldInfo State = FieldAccess.Field(NativeType, "<>1__state");

	private static readonly FieldAccess.InstanceField<ItemReceptacle, CollectableItem> Required = FieldAccess.Instance<ItemReceptacle, CollectableItem>("requiredItem");

	private static readonly FieldAccess.InstanceField<ItemReceptacle, int> RequiredCount = FieldAccess.Instance<ItemReceptacle, int>("requiredItemCount");

	private static readonly FieldAccess.InstanceField<ItemReceptacle, bool> Activated = FieldAccess.Instance<ItemReceptacle, bool>("isActivated");

	private static readonly FieldAccess.InstanceField<InteractableBase, bool> Check = FieldAccess.Instance<InteractableBase, bool>("checkControlVersion");

	private static readonly FieldAccess.InstanceField<InteractableBase, int> Version = FieldAccess.Instance<InteractableBase, int>("expectedControlVersion");

	internal static void Configure(LocalSession s, Backend engine)
	{
		Worlds.GetOrCreateValue(s).Engine = engine;
	}

	internal static IEnumerator Wrap(LocalSession s, ItemReceptacle source, IEnumerator native)
	{
		if (native.GetType() == NativeType && NativeSource.GetValue(native) == source && Activated.Get(source))
		{
			return PartyDeath.Empty();
		}
		PlayerSlot playerSlot = s.InteractionRouting.BoundFor(source);
		object obj = s.InteractionRouting.Token(source);
		if (native.GetType() != NativeType || NativeSource.GetValue(native) != source || playerSlot == null || obj == null || s.Context.IsTargetSelection || s.Context.Current != playerSlot || !s.InteractionRouting.CurrentActivation(source, obj, playerSlot) || Activated.Get(source))
		{
			return native;
		}
		World orCreateValue = Worlds.GetOrCreateValue(s);
		if (orCreateValue.Runs.Any((Run r) => (object)r.Source == source))
		{
			return PartyDeath.Empty();
		}
		Run run = new Run(s, orCreateValue, source, playerSlot, obj, native);
		LastOwners.Remove(source);
		LastOwners.Add(source, run);
		orCreateValue.Runs.Add(run);
		Iterators.Add(native, run);
		run.Outer = new OwnedRoutine(s, playerSlot, run, menu: false, terminal: true);
		Outers.Add(run.Outer, run);
		return run.Outer;
	}

	internal static bool TryCleanupOwner(LocalSession s, NPCControlBase source, out PlayerSlot? player)
	{
		player = null;
		if (!(source is ItemReceptacle key) || !LastOwners.TryGetValue(key, out Run value))
		{
			return false;
		}
		object obj = s.InteractionRouting.Token(source);
		if (obj != null && obj != value.token)
		{
			return false;
		}
		if (value.Session == s && value.Identity.Current)
		{
			player = value.Player;
		}
		return true;
	}

	internal static Coroutine Schedule(LocalSession s, IEnumerator routine)
	{
		return Worlds.GetOrCreateValue(s).Engine.Schedule(s, routine);
	}

	internal static bool OnManager(LocalSession s, IEnumerator? routine)
	{
		if (routine is OwnedRoutine key && Outers.TryGetValue(key, out Run value))
		{
			return value.Session == s;
		}
		return false;
	}

	internal static bool HoldCompletion(LocalSession s, InteractableBase source)
	{
		if (Worlds.TryGetValue(s, out World value))
		{
			return value.Runs.Any((Run r) => (object)r.Source == source && !r.Closed && !r.sourceReleased);
		}
		return false;
	}

	internal static bool Blocks(LocalSession s)
	{
		if (Worlds.TryGetValue(s, out World value))
		{
			return value.Runs.Any((Run r) => !r.Closed && !r.FinalEvent);
		}
		return false;
	}

	internal static void Tick(LocalSession s)
	{
		if (!Worlds.TryGetValue(s, out World value))
		{
			return;
		}
		Run[] array = value.Runs.ToArray();
		foreach (Run run in array)
		{
			if (!run.Identity.Current || !value.Engine.Active(run.Source) || !run.Available || (run.AnimationTaken && !run.AnimationRestored && run.Player.Hero.AnimationControlVersion != run.AnimationVersion))
			{
				run.Outer?.Dispose();
				if (!run.Identity.Current)
				{
					run.Dispose();
				}
			}
		}
	}

	internal static void Disable(LocalSession s, object source)
	{
		if (!Worlds.TryGetValue(s, out World value))
		{
			return;
		}
		Run[] array = value.Runs.ToArray();
		foreach (Run run in array)
		{
			if (run.Source == source)
			{
				run.Outer?.Dispose();
			}
		}
	}

	internal static void Retire(LocalSession s, PlayerSlot p)
	{
		if (!Worlds.TryGetValue(s, out World value))
		{
			return;
		}
		Run[] array = value.Runs.ToArray();
		foreach (Run run in array)
		{
			if (run.Player == p)
			{
				run.Outer?.Dispose();
			}
		}
	}

	internal static void Clear(LocalSession s)
	{
		if (Worlds.TryGetValue(s, out World value))
		{
			value.Epoch++;
			Run[] array = value.Runs.ToArray();
			foreach (Run obj in array)
			{
				obj.Outer?.Dispose();
				obj.Dispose();
			}
		}
	}

	internal static void Stop(HeroController hero, IEnumerator native)
	{
		if (!Iterators.TryGetValue(native, out Run value))
		{
			hero.StopAnimationControl();
			return;
		}
		bool flag = value.World.Engine.Animated(hero) || (value.initiallyAnimated && hero.AnimationControlVersion == value.AnimationVersion);
		if (flag && (object)hero == value.Player.Hero)
		{
			int animationControlVersion = hero.AnimationControlVersion;
			value.World.Engine.Stop(hero);
			value.AnimationTaken = flag;
			value.AnimationVersion = animationControlVersion + 1;
		}
	}

	internal static void Start(HeroController hero, IEnumerator native)
	{
		if (!Iterators.TryGetValue(native, out Run value))
		{
			hero.StartAnimationControl();
		}
		else
		{
			value.RestoreAnimation();
		}
	}

	internal static void Play(tk2dSpriteAnimator sprite, tk2dSpriteAnimationClip clip, IEnumerator native)
	{
		if (!Iterators.TryGetValue(native, out Run value))
		{
			sprite.Play(clip);
		}
		else if (value.MayAnimate)
		{
			value.World.Engine.Play(sprite, clip);
		}
	}

	internal static bool MayPlay(IEnumerator native)
	{
		if (Iterators.TryGetValue(native, out Run value))
		{
			return value.MayAnimate;
		}
		return true;
	}

	internal static void Enable(InteractableBase source, IEnumerator native)
	{
		if (!Iterators.TryGetValue(native, out Run value))
		{
			FieldAccess.OpenMethod<Action<InteractableBase>>(typeof(InteractableBase), "EnableInteraction", Array.Empty<Type>())(source);
		}
		else
		{
			value.EnableSource();
		}
	}

	internal static IEnumerator Child(MonoBehaviour source, IEnumerator child, IEnumerator native)
	{
		if (!Iterators.TryGetValue(native, out Run value))
		{
			return child;
		}
		value.ChildRoutine = new OwnedRoutine(value.Session, value.Player, new AnimationChild(value, child), menu: false, terminal: true);
		return value.ChildRoutine;
	}
}
