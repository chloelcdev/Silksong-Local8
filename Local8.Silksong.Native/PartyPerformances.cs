using System;
using System.Collections.Generic;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyPerformances
{
	private sealed class Region
	{
		internal readonly object Body;

		internal readonly ActorHandle Handle;

		internal Region(object body, ActorHandle handle)
		{
			Body = body;
			Handle = handle;
		}
	}

	private sealed class NativeBackend : PerformanceBackend
	{
		private readonly LocalSession s;

		private static readonly FieldAccess.StaticField<HeroPerformanceRegion?> Instance = FieldAccess.Static<HeroPerformanceRegion>(typeof(HeroPerformanceRegion), "_instance");

		private static readonly FieldAccess.InstanceField<HeroPerformanceRegion, bool> IsPlaying = FieldAccess.Instance<HeroPerformanceRegion, bool>("isPerforming");

		private static readonly FieldAccess.StaticField<Action?> Started = FieldAccess.Static<Action>(typeof(HeroPerformanceRegion), "StartedPerforming");

		private static readonly FieldAccess.StaticField<Action?> Stopped = FieldAccess.Static<Action>(typeof(HeroPerformanceRegion), "StoppedPerforming");

		private static readonly Func<HeroPerformanceRegion, Transform, bool, HeroPerformanceRegion.AffectedState> NativeAffected = FieldAccess.OpenMethod<Func<HeroPerformanceRegion, Transform, bool, HeroPerformanceRegion.AffectedState>>(typeof(HeroPerformanceRegion), "InternalGetAffectedRange", new Type[2]
		{
			typeof(Transform),
			typeof(bool)
		});

		private static readonly Func<HeroPerformanceRegion, Transform, float, HeroPerformanceRegion.AffectedState> NativeRadius = FieldAccess.OpenMethod<Func<HeroPerformanceRegion, Transform, float, HeroPerformanceRegion.AffectedState>>(typeof(HeroPerformanceRegion), "InternalGetAffectedRangeWithRadius", new Type[2]
		{
			typeof(Transform),
			typeof(float)
		});

		private static readonly Func<HeroPerformanceRegion, Vector2, float, bool> NativeRange = FieldAccess.OpenMethod<Func<HeroPerformanceRegion, Vector2, float, bool>>(typeof(HeroPerformanceRegion), "InternalIsInRange", new Type[2]
		{
			typeof(Vector2),
			typeof(float)
		});

		private static readonly FieldAccess.InstanceField<HeroPerformanceRegion, Coroutine?>[] Routines = new FieldAccess.InstanceField<HeroPerformanceRegion, Coroutine>[3]
		{
			FieldAccess.Instance<HeroPerformanceRegion, Coroutine>("amplifyAudioFadeRoutine"),
			FieldAccess.Instance<HeroPerformanceRegion, Coroutine>("endAmplifyEffectRoutineA"),
			FieldAccess.Instance<HeroPerformanceRegion, Coroutine>("endAmplifyEffectRoutineB")
		};

		private static readonly FieldAccess.InstanceField<HeroPerformanceRegion, AudioSource?> Amplify = FieldAccess.Instance<HeroPerformanceRegion, AudioSource>("amplifyAudioSource");

		private static readonly FieldAccess.InstanceField<HeroPerformanceRegion, AudioSource?> Instrument = FieldAccess.Instance<HeroPerformanceRegion, AudioSource>("needolinAudioSource");

		private static readonly FieldAccess.InstanceField<HeroPerformanceRegion, Animator?> EffectA = FieldAccess.Instance<HeroPerformanceRegion, Animator>("amplifyEffect");

		private static readonly FieldAccess.InstanceField<HeroPerformanceRegion, Animator?> EffectB = FieldAccess.Instance<HeroPerformanceRegion, Animator>("amplifyEffectB");

		internal override object? Current
		{
			get
			{
				return Instance.Get();
			}
			set
			{
				Instance.Set((HeroPerformanceRegion)value);
			}
		}

		internal NativeBackend(LocalSession s)
		{
			this.s = s;
		}

		internal override bool Exists(object region)
		{
			if (region is HeroPerformanceRegion heroPerformanceRegion)
			{
				return heroPerformanceRegion;
			}
			return false;
		}

		internal override bool Available(object region)
		{
			if (region is HeroPerformanceRegion heroPerformanceRegion && (bool)heroPerformanceRegion)
			{
				return heroPerformanceRegion.isActiveAndEnabled;
			}
			return false;
		}

		internal override bool Playing(object region)
		{
			return IsPlaying.Get((HeroPerformanceRegion)region);
		}

		internal override void Stop(object region)
		{
			HeroPerformanceRegion.IsPerforming = false;
		}

		internal override void Silence(object region)
		{
			HeroPerformanceRegion r = (HeroPerformanceRegion)region;
			List<Exception> errors = new List<Exception>();
			FieldAccess.InstanceField<HeroPerformanceRegion, Coroutine>[] routines = Routines;
			foreach (FieldAccess.InstanceField<HeroPerformanceRegion, Coroutine> instanceField in routines)
			{
				Coroutine routine = instanceField.Get(r);
				instanceField.Set(r, null);
				if (routine != null)
				{
					Clean(() =>
					{
						r.StopCoroutine(routine);
					});
				}
			}
			Clean(() =>
			{
				AudioSource audioSource = Amplify.Get(r);
				if ((bool)audioSource)
				{
					audioSource.Stop();
				}
			});
			Clean(() =>
			{
				AudioSource audioSource = Instrument.Get(r);
				if ((bool)audioSource)
				{
					audioSource.Stop();
				}
			});
			Clean(() =>
			{
				Animator animator = EffectA.Get(r);
				if ((bool)animator)
				{
					animator.gameObject.SetActive(value: false);
				}
			});
			Clean(() =>
			{
				Animator animator = EffectB.Get(r);
				if ((bool)animator)
				{
					animator.gameObject.SetActive(value: false);
				}
			});
			if (errors.Count > 0)
			{
				throw new AggregateException("Needolin cancellation", errors);
			}
			void Clean(Action action)
			{
				try
				{
					action();
				}
				catch (Exception item)
				{
					errors.Add(item);
				}
			}
		}

		internal override HeroPerformanceRegion.AffectedState Affected(object region, Transform target, bool unlimited)
		{
			return NativeAffected((HeroPerformanceRegion)region, target, unlimited);
		}

		internal override HeroPerformanceRegion.AffectedState AffectedRadius(object region, Transform target, float radius)
		{
			return NativeRadius((HeroPerformanceRegion)region, target, radius);
		}

		internal override bool InRange(object region, Vector2 point, float range)
		{
			return NativeRange((HeroPerformanceRegion)region, point, range);
		}

		internal override Action? Notification(bool started)
		{
			if (!started)
			{
				return Stopped.Get();
			}
			return Started.Get();
		}

		internal override PlayerSlot? Owner(Delegate callback)
		{
			return s.ResolveDelegateOwner(callback.Target);
		}

		internal static Action? ReadNotification(bool started)
		{
			if (!started)
			{
				return Stopped.Get();
			}
			return Started.Get();
		}
	}

	private readonly LocalSession s;

	private readonly PerformanceBackend backend;

	private readonly Region?[] regions = new Region[8];

	internal string LastError = "";

	internal int Count
	{
		get
		{
			int num = 0;
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				if (Playing(playerSlot, regions[playerSlot.Index]))
				{
					num++;
				}
			}
			return num;
		}
	}

	internal bool Any => Count > 0;

	internal bool IsPersonal
	{
		get
		{
			if (s.Context.Current != null)
			{
				return !s.Context.IsTargetSelection;
			}
			return false;
		}
	}

	internal object? PrimaryFallback => backend.Current;

	internal PartyPerformances(LocalSession s)
		: this(s, new NativeBackend(s))
	{
	}

	internal PartyPerformances(LocalSession s, PerformanceBackend backend)
	{
		this.s = s;
		this.backend = backend;
	}

	internal void Bind(PlayerSlot p, object? region)
	{
		if (!s.IsCurrent(p))
		{
			return;
		}
		Region region2 = regions[p.Index];
		if (region2 == null || region2.Body != region || !(region2.Handle == p.Handle))
		{
			if (region2 != null)
			{
				Retire(p);
			}
			regions[p.Index] = ((region == null) ? null : new Region(region, p.Handle));
		}
	}

	private bool Current(PlayerSlot p, Region? region)
	{
		if (region != null && region.Handle == p.Handle && s.IsCurrent(p))
		{
			return backend.Exists(region.Body);
		}
		return false;
	}

	private bool Playing(PlayerSlot p, Region? region)
	{
		if (Current(p, region) && backend.Available(region.Body) && PartySwitches.Eligible(s, p))
		{
			return backend.Playing(region.Body);
		}
		return false;
	}

	internal void Apply(PlayerSlot p)
	{
		backend.Current = (Current(p, regions[p.Index]) ? regions[p.Index].Body : null);
	}

	internal Action? Notification(bool started)
	{
		PlayerSlot playerSlot = (s.Context.IsTargetSelection ? null : (s.Context.Current ?? s.Primary));
		bool flag = Count == (started ? 1 : 0);
		Action action = backend.Notification(started);
		if (action == null)
		{
			return null;
		}
		List<(Action callback, PlayerSlot? owner, ActorHandle handle)> selected = new List<(Action, PlayerSlot, ActorHandle)>();
		Delegate[] invocationList = action.GetInvocationList();
		foreach (Delegate obj in invocationList)
		{
			PlayerSlot playerSlot2 = backend.Owner(obj);
			bool num;
			if (playerSlot2 != null)
			{
				if (playerSlot2 != playerSlot)
				{
					continue;
				}
				num = s.IsCurrent(playerSlot2);
			}
			else
			{
				num = flag;
			}
			if (num)
			{
				selected.Add(((Action)obj, playerSlot2, playerSlot2?.Handle ?? default(ActorHandle)));
			}
		}
		if (selected.Count == 0)
		{
			return null;
		}
		return () =>
		{
			foreach (var item in selected)
			{
				if (item.owner == null || (!(item.owner.Handle != item.handle) && s.IsCurrent(item.owner)))
				{
					if (item.owner == null)
					{
						if (Any != started)
						{
							continue;
						}
					}
					else if (!Current(item.owner, regions[item.owner.Index]) || backend.Playing(regions[item.owner.Index].Body) != started)
					{
						continue;
					}
					try
					{
						using (s.Context.Enter(item.owner ?? s.Primary, item.owner == null))
						{
							item.callback();
						}
					}
					catch (Exception ex)
					{
						LastError = ex.ToString();
					}
				}
			}
		};
	}

	private static HeroPerformanceRegion.AffectedState Stronger(HeroPerformanceRegion.AffectedState a, HeroPerformanceRegion.AffectedState b)
	{
		if (a == HeroPerformanceRegion.AffectedState.ActiveInner || b == HeroPerformanceRegion.AffectedState.ActiveInner)
		{
			return HeroPerformanceRegion.AffectedState.ActiveInner;
		}
		if (a != HeroPerformanceRegion.AffectedState.ActiveOuter && b != HeroPerformanceRegion.AffectedState.ActiveOuter)
		{
			return HeroPerformanceRegion.AffectedState.None;
		}
		return HeroPerformanceRegion.AffectedState.ActiveOuter;
	}

	internal HeroPerformanceRegion.AffectedState Affected(Transform target, bool unlimited)
	{
		HeroPerformanceRegion.AffectedState affectedState = HeroPerformanceRegion.AffectedState.None;
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (Playing(playerSlot, regions[playerSlot.Index]))
			{
				affectedState = Stronger(affectedState, backend.Affected(regions[playerSlot.Index].Body, target, unlimited));
			}
		}
		return affectedState;
	}

	internal HeroPerformanceRegion.AffectedState AffectedRadius(Transform target, float radius)
	{
		HeroPerformanceRegion.AffectedState affectedState = HeroPerformanceRegion.AffectedState.None;
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (Playing(playerSlot, regions[playerSlot.Index]))
			{
				affectedState = Stronger(affectedState, backend.AffectedRadius(regions[playerSlot.Index].Body, target, radius));
			}
		}
		return affectedState;
	}

	internal bool InRange(Vector2 point, float range)
	{
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (Playing(playerSlot, regions[playerSlot.Index]) && backend.InRange(regions[playerSlot.Index].Body, point, range))
			{
				return true;
			}
		}
		return false;
	}

	internal bool Destroy(object region)
	{
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			Region region2 = regions[playerSlot.Index];
			if (region2 != null && region2.Body == region)
			{
				Retire(playerSlot);
				return playerSlot.Index != 0;
			}
		}
		return false;
	}

	private void Stop(PlayerSlot p, Region row)
	{
		if (!Current(p, row) || !backend.Playing(row.Body))
		{
			return;
		}
		using (s.Context.Enter(p))
		{
			backend.Stop(row.Body);
		}
	}

	internal void Cancel(PlayerSlot p)
	{
		Region region = regions[p.Index];
		if (!Current(p, region))
		{
			return;
		}
		using (s.Context.Enter(p))
		{
			try
			{
				Stop(p, region);
			}
			catch (Exception ex)
			{
				LastError = ex.ToString();
			}
			finally
			{
				try
				{
					backend.Silence(region.Body);
				}
				catch (Exception ex2)
				{
					LastError = ex2.ToString();
				}
			}
		}
	}

	internal void Retire(PlayerSlot p)
	{
		Region region = regions[p.Index];
		if (region == null)
		{
			return;
		}
		try
		{
			Cancel(p);
		}
		catch (Exception ex)
		{
			LastError = ex.ToString();
		}
		finally
		{
			if (regions[p.Index] == region)
			{
				regions[p.Index] = null;
			}
		}
	}

	internal void Tick()
	{
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			Region region = regions[playerSlot.Index];
			if (region != null && !Playing(playerSlot, region))
			{
				if (!Current(playerSlot, region))
				{
					regions[playerSlot.Index] = null;
				}
				else if (backend.Playing(region.Body))
				{
					Cancel(playerSlot);
				}
			}
		}
	}

	internal void StopAll()
	{
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (regions[playerSlot.Index] != null)
			{
				Cancel(playerSlot);
			}
		}
	}

	internal void Clear()
	{
		object current = (Current(s.Primary, regions[0]) ? regions[0].Body : null);
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot p in slots)
		{
			Retire(p);
		}
		backend.Current = current;
	}

	internal object Snapshot()
	{
		return new
		{
			performing = Count,
			error = LastError
		};
	}

	internal static Action? NativeNotification(bool started)
	{
		return NativeBackend.ReadNotification(started);
	}
}
