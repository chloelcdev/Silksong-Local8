using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyBounces
{
	private readonly struct SourceStamp
	{
		internal readonly ActorHandle Handle;

		internal readonly bool Owned;

		internal SourceStamp(ActorHandle handle, bool owned)
		{
			Handle = handle;
			Owned = owned;
		}
	}

	private sealed class NativeBackend : BounceBackend
	{
		private readonly LocalSession s;

		private static readonly FieldAccess.StaticField<int> Pulls = FieldAccess.Static<int>(typeof(BounceShared), "pullingCount");

		private static readonly FieldAccess.StaticField<int> Control = FieldAccess.Static<int>(typeof(BounceShared), "controlVersion");

		private static readonly FieldAccess.StaticField<int> Animation = FieldAccess.Static<int>(typeof(BounceShared), "animationVersion");

		private static readonly FieldAccess.StaticField<int> LastAttack = FieldAccess.Static<int>(typeof(BouncePod), "_lastAttackCount");

		private static readonly FieldAccess.StaticField<BouncePod?> CurrentPod = FieldAccess.Static<BouncePod>(typeof(BouncePod), "_currentBouncer");

		private static readonly FieldAccess.StaticField<BounceBalloon?> CurrentBalloon = FieldAccess.Static<BounceBalloon>(typeof(BounceBalloon), "activeBalloon");

		private static readonly FieldAccess.StaticField<List<(BouncePod, HitInstance)>> QueuedBounce = FieldAccess.Static<List<(BouncePod, HitInstance)>>(typeof(BouncePod), "_queuedBounceHits");

		private static readonly FieldAccess.StaticField<List<(BouncePod, HitInstance)>> QueuedInert = FieldAccess.Static<List<(BouncePod, HitInstance)>>(typeof(BouncePod), "_queuedInertHits");

		private static readonly FieldAccess.InstanceField<BouncePod, bool> PodBusy = FieldAccess.Instance<BouncePod, bool>("doingBouncePull");

		private static readonly FieldAccess.InstanceField<BounceBalloon, bool> BalloonBusy = FieldAccess.Instance<BounceBalloon, bool>("bouncePullStarted");

		private static readonly FieldAccess.InstanceField<BounceBalloon, Action?> BalloonEnd = FieldAccess.Instance<BounceBalloon, Action>("onBounceEnd");

		private static readonly FieldAccess.InstanceField<BouncePod, Stack<Coroutine>> PodRoutines = FieldAccess.Instance<BouncePod, Stack<Coroutine>>("bouncePullRoutines");

		private static readonly Action<BouncePod> Late = (Action<BouncePod>)Delegate.CreateDelegate(typeof(Action<BouncePod>), typeof(BouncePod).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic));

		private static readonly Action<BouncePod> CancelPull = (Action<BouncePod>)Delegate.CreateDelegate(typeof(Action<BouncePod>), typeof(BouncePod).GetMethod("CancelBouncePull", BindingFlags.Instance | BindingFlags.NonPublic));

		internal override bool CanAdvance => s.GameplayAllowed;

		internal override List<(BouncePod, HitInstance)> BounceHits => QueuedBounce.Get();

		internal override List<(BouncePod, HitInstance)> InertHits => QueuedInert.Get();

		internal NativeBackend(LocalSession s)
		{
			this.s = s;
		}

		internal override BounceGlobals Read()
		{
			return new BounceGlobals(Pulls.Get(), Control.Get(), Animation.Get(), LastAttack.Get(), CurrentPod.Get(), CurrentBalloon.Get());
		}

		internal override void Write(BounceGlobals v)
		{
			Pulls.Set(v.Pulls);
			Control.Set(v.Control);
			Animation.Set(v.Animation);
			LastAttack.Set(v.LastAttack);
			CurrentPod.Set(v.Pod);
			CurrentBalloon.Set(v.Balloon);
		}

		internal override PlayerSlot? Owner(HitInstance hit)
		{
			return s.Resolve(hit.Source);
		}

		internal override bool Stale(HitInstance hit)
		{
			return s.RetiredSource(hit.Source);
		}

		internal override bool Available(BouncePod pod)
		{
			if ((bool)pod)
			{
				return pod.isActiveAndEnabled;
			}
			return false;
		}

		internal override bool Alive(object target)
		{
			if (target is UnityEngine.Object obj)
			{
				return obj;
			}
			return false;
		}

		internal override bool IsPod(object target)
		{
			return target is BouncePod;
		}

		internal override bool Busy(object target)
		{
			if (!(target is BouncePod instance))
			{
				if (target is BounceBalloon instance2)
				{
					if (!BalloonBusy.Get(instance2))
					{
						return BalloonEnd.Get(instance2) != null;
					}
					return true;
				}
				return false;
			}
			return PodBusy.Get(instance);
		}

		internal override void Process(BouncePod host)
		{
			Late(host);
		}

		internal override void Cancel(object target)
		{
			if (target is BounceBalloon bounceBalloon)
			{
				bounceBalloon.CancelBounce();
			}
			else
			{
				if (!(target is BouncePod bouncePod))
				{
					return;
				}
				List<Exception> list = null;
				Stack<Coroutine> stack = PodRoutines.Get(bouncePod);
				while (stack.Count > 0)
				{
					try
					{
						bouncePod.StopCoroutine(stack.Pop());
					}
					catch (Exception item)
					{
						(list ?? (list = new List<Exception>())).Add(item);
					}
				}
				try
				{
					CancelPull(bouncePod);
				}
				catch (Exception item2)
				{
					(list ?? (list = new List<Exception>())).Add(item2);
				}
				finally
				{
					if ((object)CurrentPod.Get() == bouncePod)
					{
						CurrentPod.Set(null);
					}
				}
				if (list != null)
				{
					throw new AggregateException("Native pod cancellation", list);
				}
			}
		}
	}

	private readonly LocalSession s;

	private readonly BounceBackend backend;

	private readonly Dictionary<object, ActorHandle> owners = new Dictionary<object, ActorHandle>(ReferenceComparer<object>.Instance);

	private readonly Dictionary<GameObject, SourceStamp> sources = new Dictionary<GameObject, SourceStamp>(ReferenceComparer<GameObject>.Instance);

	private readonly List<(BouncePod, HitInstance)>[] bounce = new List<(BouncePod, HitInstance)>[8];

	private readonly List<(BouncePod, HitInstance)>[] inert = new List<(BouncePod, HitInstance)>[8];

	private readonly ActorHandle[] handles = new ActorHandle[8];

	private readonly List<(BouncePod, HitInstance)> laterBounce = new List<(BouncePod, HitInstance)>();

	private readonly List<(BouncePod, HitInstance)> laterInert = new List<(BouncePod, HitInstance)>();

	private bool processing;

	private bool allowNative;

	private ActorHandle active;

	internal string LastError = "";

	internal PartyBounces(LocalSession s)
		: this(s, new NativeBackend(s))
	{
	}

	internal PartyBounces(LocalSession s, BounceBackend backend)
	{
		this.s = s;
		this.backend = backend;
		for (int i = 0; i < 8; i++)
		{
			bounce[i] = new List<(BouncePod, HitInstance)>();
			inert[i] = new List<(BouncePod, HitInstance)>();
		}
	}

	internal void Capture(PlayerSlot p)
	{
		p.Bounce = backend.Read();
	}

	internal void Apply(PlayerSlot p)
	{
		backend.Write(p.Bounce);
	}

	private PlayerSlot? Current(ActorHandle handle)
	{
		if ((uint)handle.Slot >= 8u || !(s.Slots[handle.Slot].Handle == handle) || !s.IsCurrent(s.Slots[handle.Slot]))
		{
			return null;
		}
		return s.Slots[handle.Slot];
	}

	private bool Eligible(PlayerSlot p)
	{
		if (s.IsCurrent(p) && p.Requested && p.Ready && p.Connected && !p.Down && !p.Suspended && !p.WaitingForExit && p.Error.Length == 0 && p.Data.health > 0 && !s.Rescue.IsGhost(p))
		{
			HeroControllerStates cState = p.Hero.cState;
			if (cState == null || !cState.hazardDeath)
			{
				HeroControllerStates cState2 = p.Hero.cState;
				if (cState2 == null)
				{
					return true;
				}
				return !cState2.dead;
			}
		}
		return false;
	}

	private bool Pending(object target)
	{
		if (!backend.IsPod(target))
		{
			return false;
		}
		foreach (var bounceHit in backend.BounceHits)
		{
			if (backend.MatchesTarget(bounceHit, target))
			{
				return true;
			}
		}
		foreach (var inertHit in backend.InertHits)
		{
			if (backend.MatchesTarget(inertHit, target))
			{
				return true;
			}
		}
		return false;
	}

	internal bool EnterHit(object target, HitInstance hit, bool remember, out NativeContext.Lease context)
	{
		context = default;
		if (!backend.CanAdvance)
		{
			return false;
		}
		PlayerSlot playerSlot = backend.Owner(hit);
		bool flag = playerSlot != null;
		if (playerSlot == null)
		{
			if (backend.Stale(hit))
			{
				return false;
			}
			playerSlot = s.Primary;
		}
		if (!Eligible(playerSlot))
		{
			return false;
		}
		if (owners.TryGetValue(target, out var value) && value != playerSlot.Handle && (backend.Busy(target) || Pending(target)))
		{
			return false;
		}
		if (backend.IsPod(target) && (object)hit.Source != null && sources.TryGetValue(hit.Source, out var value2) && (value2.Handle != playerSlot.Handle || value2.Owned != flag))
		{
			return false;
		}
		context = s.Context.Enter(playerSlot);
		if (remember)
		{
			owners[target] = playerSlot.Handle;
			if (backend.IsPod(target) && (object)hit.Source != null)
			{
				sources[hit.Source] = new SourceStamp(playerSlot.Handle, flag);
			}
		}
		return true;
	}

	internal bool Scope(object target, bool destroying, out NativeContext.Lease context)
	{
		context = default;
		if (!owners.TryGetValue(target, out var value))
		{
			return true;
		}
		PlayerSlot playerSlot = Current(value);
		if (playerSlot == null)
		{
			return destroying;
		}
		context = s.Context.Enter(playerSlot);
		return true;
	}

	internal void Forget(object target)
	{
		owners.Remove(target);
	}

	private PlayerSlot? QueuedOwner((BouncePod, HitInstance) hit)
	{
		if (!backend.Available(hit.Item1) || backend.Stale(hit.Item2))
		{
			return null;
		}
		PlayerSlot playerSlot = backend.Owner(hit.Item2);
		if ((object)hit.Item2.Source != null && sources.TryGetValue(hit.Item2.Source, out var value))
		{
			PlayerSlot playerSlot2 = Current(value.Handle);
			if (playerSlot2 == null)
			{
				return null;
			}
			if (!value.Owned)
			{
				if (playerSlot != null || playerSlot2 != s.Primary)
				{
					return null;
				}
				return playerSlot2;
			}
			if (playerSlot2 != playerSlot)
			{
				return null;
			}
			return playerSlot2;
		}
		return playerSlot ?? s.Primary;
	}

	private void Harvest(List<(BouncePod, HitInstance)> list, List<(BouncePod, HitInstance)>[] buckets)
	{
		foreach (var item in list)
		{
			PlayerSlot playerSlot = QueuedOwner(item);
			if (playerSlot != null && Eligible(playerSlot))
			{
				handles[playerSlot.Index] = playerSlot.Handle;
				buckets[playerSlot.Index].Add(item);
			}
		}
		list.Clear();
	}

	internal void ClearProcessed(List<(BouncePod, HitInstance)> list)
	{
		if (processing)
		{
			List<(BouncePod, HitInstance)> list2 = ((list == backend.BounceHits) ? laterBounce : laterInert);
			foreach (var item in list)
			{
				PlayerSlot playerSlot = QueuedOwner(item);
				if (playerSlot != null && Eligible(playerSlot) && playerSlot.Handle != active)
				{
					list2.Add(item);
				}
			}
		}
		list.Clear();
	}

	internal bool Tick(BouncePod host)
	{
		if (processing)
		{
			if (allowNative)
			{
				allowNative = false;
				return true;
			}
			return false;
		}
		if (!backend.CanAdvance)
		{
			return false;
		}
		if (backend.BounceHits.Count == 0 && backend.InertHits.Count == 0)
		{
			sources.Clear();
			return false;
		}
		Harvest(backend.BounceHits, bounce);
		Harvest(backend.InertHits, inert);
		processing = true;
		try
		{
			for (int i = 0; i < 8; i++)
			{
				if (bounce[i].Count == 0 && inert[i].Count == 0)
				{
					continue;
				}
				PlayerSlot playerSlot = Current(handles[i]);
				if (playerSlot == null || !Eligible(playerSlot))
				{
					continue;
				}
				bounce[i].RemoveAll(((BouncePod, HitInstance) h) => !backend.Available(h.Item1));
				inert[i].RemoveAll(((BouncePod, HitInstance) h) => !backend.Available(h.Item1));
				if (bounce[i].Count == 0 && inert[i].Count == 0)
				{
					continue;
				}
				using (s.Context.Enter(playerSlot))
				{
					active = playerSlot.Handle;
					backend.BounceHits.AddRange(bounce[i]);
					backend.InertHits.AddRange(inert[i]);
					allowNative = true;
					try
					{
						backend.Process(host);
					}
					catch (Exception ex)
					{
						LastError = ex.ToString();
						CancelOwned(playerSlot);
					}
					finally
					{
						allowNative = false;
						ClearProcessed(backend.BounceHits);
						ClearProcessed(backend.InertHits);
						active = default;
					}
				}
			}
		}
		finally
		{
			processing = (allowNative = false);
			active = default;
			for (int num = 0; num < 8; num++)
			{
				bounce[num].Clear();
				inert[num].Clear();
				handles[num] = default;
			}
			backend.BounceHits.AddRange(laterBounce);
			backend.InertHits.AddRange(laterInert);
			laterBounce.Clear();
			laterInert.Clear();
			if (backend.BounceHits.Count == 0 && backend.InertHits.Count == 0)
			{
				sources.Clear();
			}
		}
		return false;
	}

	private void CancelOwned(PlayerSlot p)
	{
		KeyValuePair<object, ActorHandle>[] array = owners.ToArray();
		for (int i = 0; i < array.Length; i++)
		{
			KeyValuePair<object, ActorHandle> keyValuePair = array[i];
			if (keyValuePair.Value == p.Handle && backend.Alive(keyValuePair.Key) && backend.Busy(keyValuePair.Key))
			{
				try
				{
					backend.Cancel(keyValuePair.Key);
				}
				catch (Exception ex)
				{
					LastError = LastError + "\nCancel: " + ex;
				}
			}
		}
	}

	internal void Retire(PlayerSlot p)
	{
		if (s.IsCurrent(p))
		{
			using (s.Context.Enter(p))
			{
				CancelOwned(p);
			}
		}
		KeyValuePair<object, ActorHandle>[] array = owners.ToArray();
		for (int i = 0; i < array.Length; i++)
		{
			KeyValuePair<object, ActorHandle> keyValuePair = array[i];
			if (keyValuePair.Value == p.Handle)
			{
				owners.Remove(keyValuePair.Key);
			}
		}
		backend.BounceHits.RemoveAll(Owned);
		backend.InertHits.RemoveAll(Owned);
		laterBounce.RemoveAll(Owned);
		laterInert.RemoveAll(Owned);
		KeyValuePair<GameObject, SourceStamp>[] array2 = sources.ToArray();
		for (int i = 0; i < array2.Length; i++)
		{
			KeyValuePair<GameObject, SourceStamp> keyValuePair2 = array2[i];
			if (keyValuePair2.Value.Handle == p.Handle)
			{
				sources.Remove(keyValuePair2.Key);
			}
		}
		bool Owned((BouncePod, HitInstance) h)
		{
			if ((object)h.Item2.Source != null && sources.TryGetValue(h.Item2.Source, out var value))
			{
				return value.Handle == p.Handle;
			}
			return false;
		}
	}

	internal void Clear()
	{
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot p in slots)
		{
			Retire(p);
		}
		owners.Clear();
		sources.Clear();
		laterBounce.Clear();
		laterInert.Clear();
		for (int j = 0; j < 8; j++)
		{
			bounce[j].Clear();
			inert[j].Clear();
			handles[j] = default;
		}
	}

	internal object Snapshot()
	{
		return new
		{
			pending = backend.BounceHits.Count + backend.InertHits.Count,
			tracked = owners.Count,
			processing = processing,
			error = LastError
		};
	}
}
