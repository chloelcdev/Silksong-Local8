using System;
using System.Collections.Generic;
using System.Linq;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyHarpoons
{
	private sealed class Row
	{
		internal readonly ActorHandle?[] Riders = new ActorHandle?[8];
	}

	private sealed class NativeBackend : HarpoonBackend
	{
		private static readonly FieldAccess.InstanceField<HarpoonRingSlider, bool> On = FieldAccess.Instance<HarpoonRingSlider, bool>("isOnRing");

		private static readonly FieldAccess.InstanceField<HarpoonRingSlider, bool> Activated = FieldAccess.Instance<HarpoonRingSlider, bool>("isRingActivated");

		private static readonly FieldAccess.InstanceField<HarpoonRingSlider, bool> Delay = FieldAccess.Instance<HarpoonRingSlider, bool>("isInDelay");

		private static readonly FieldAccess.InstanceField<HarpoonRingSlider, Coroutine?> Routine = FieldAccess.Instance<HarpoonRingSlider, Coroutine>("moveRoutine");

		private static readonly FieldAccess.InstanceField<HarpoonRingSlider, GameObject> Camera = FieldAccess.Instance<HarpoonRingSlider, GameObject>("camLockOnRing");

		private static readonly Action<HarpoonRingSlider> Off = FieldAccess.OpenMethod<Action<HarpoonRingSlider>>(typeof(HarpoonRingSlider), "HeroOffRing", Array.Empty<Type>());

		private static readonly Action<HarpoonRingSlider> Stop = FieldAccess.OpenMethod<Action<HarpoonRingSlider>>(typeof(HarpoonRingSlider), "Stopped", Array.Empty<Type>());

		private static readonly FieldAccess.InstanceField<HarpoonRingSlideLock, Coroutine?> LockRoutine = FieldAccess.Instance<HarpoonRingSlideLock, Coroutine>("dropRoutine");

		private static readonly FieldAccess.InstanceField<HarpoonRingSlideLock, bool> LockComplete = FieldAccess.Instance<HarpoonRingSlideLock, bool>("isComplete");

		private static readonly Action<HarpoonRingSlideLock> LockOff = FieldAccess.OpenMethod<Action<HarpoonRingSlideLock>>(typeof(HarpoonRingSlideLock), "HeroOffRing", Array.Empty<Type>());

		private static readonly FieldAccess.InstanceField<HarpoonRingSlideLock, Transform> LockRing = FieldAccess.Instance<HarpoonRingSlideLock, Transform>("ring");

		private static readonly FieldAccess.InstanceField<HarpoonRingSlideLock, Vector3> LockOrigin = FieldAccess.Instance<HarpoonRingSlideLock, Vector3>("initialRingPos");

		private static readonly FieldAccess.InstanceField<HarpoonRingSlideLock, Vector2> LockOffset = FieldAccess.Instance<HarpoonRingSlideLock, Vector2>("dropOffset");

		private static readonly FieldAccess.InstanceField<HarpoonRingSlideLock, UnlockablePropBase[]> LockDoors = FieldAccess.Instance<HarpoonRingSlideLock, UnlockablePropBase[]>("unlockables");

		internal override bool Active(object ring)
		{
			if (ring is Behaviour behaviour && (bool)behaviour)
			{
				return behaviour.isActiveAndEnabled;
			}
			return false;
		}

		internal override bool Engageable(object ring)
		{
			if (!(ring is HarpoonRingSlider instance))
			{
				if (ring is HarpoonRingSlideLock instance2)
				{
					if (LockComplete.Get(instance2))
					{
						return LockRoutine.Get(instance2) != null;
					}
					return true;
				}
				return false;
			}
			return Activated.Get(instance);
		}

		internal override bool Occupied(object ring)
		{
			if (!(ring is HarpoonRingSlider instance))
			{
				return LockRoutine.Get((HarpoonRingSlideLock)ring) != null;
			}
			return On.Get(instance);
		}

		internal override void Occupied(object ring, bool value)
		{
			if (ring is HarpoonRingSlider instance)
			{
				On.Set(instance, value);
			}
		}

		internal override void Leave(object ring)
		{
			if (ring is HarpoonRingSlider obj)
			{
				Off(obj);
			}
			else
			{
				LockOff((HarpoonRingSlideLock)ring);
			}
		}

		internal override void Impact(PlayerSlot p)
		{
			FSMUtility.SendEventToGameObject(p.Hero.gameObject, "RING DROP IMPACT");
		}

		internal override void Finished(object ring)
		{
			if (!(ring is HarpoonRingSlideLock harpoonRingSlideLock) || !harpoonRingSlideLock || LockRoutine.Get(harpoonRingSlideLock) == null)
			{
				return;
			}
			LockRoutine.Set(harpoonRingSlideLock, null);
			if (!LockComplete.Get(harpoonRingSlideLock))
			{
				return;
			}
			List<Exception> list = new List<Exception>();
			try
			{
				Transform transform = LockRing.Get(harpoonRingSlideLock);
				if ((bool)transform)
				{
					transform.localPosition = LockOrigin.Get(harpoonRingSlideLock) + (Vector3)LockOffset.Get(harpoonRingSlideLock);
				}
			}
			catch (Exception item)
			{
				list.Add(item);
			}
			UnlockablePropBase[] array = LockDoors.Get(harpoonRingSlideLock);
			foreach (UnlockablePropBase unlockablePropBase in array)
			{
				try
				{
					if ((bool)unlockablePropBase)
					{
						unlockablePropBase.Opened();
					}
				}
				catch (Exception item2)
				{
					list.Add(item2);
				}
			}
			if (list.Count <= 0)
			{
				return;
			}
			throw new AggregateException("Harpoon committed unlock", list);
		}

		internal override void Reset(object ring)
		{
			if (ring is HarpoonRingSlideLock harpoonRingSlideLock && (bool)harpoonRingSlideLock)
			{
				Coroutine coroutine = LockRoutine.Get(harpoonRingSlideLock);
				try
				{
					Finished(harpoonRingSlideLock);
					return;
				}
				finally
				{
					if (coroutine != null)
					{
						harpoonRingSlideLock.StopCoroutine(coroutine);
					}
				}
			}
			HarpoonRingSlider r = ring as HarpoonRingSlider;
			if ((object)r == null || !r)
			{
				return;
			}
			List<Exception> errors = new List<Exception>();
			Coroutine routine = Routine.Get(r);
			Clean(() =>
			{
				Routine.Set(r, null);
			});
			if (routine != null)
			{
				Clean(() =>
				{
					r.StopCoroutine(routine);
				});
			}
			Clean(() =>
			{
				On.Set(r, value: false);
			});
			Clean(() =>
			{
				Delay.Set(r, value: false);
			});
			Clean(() =>
			{
				Stop(r);
			});
			Clean(() =>
			{
				GameObject gameObject = Camera.Get(r);
				if ((bool)gameObject)
				{
					gameObject.SetActive(value: false);
				}
			});
			if (errors.Count <= 0)
			{
				return;
			}
			throw new AggregateException("Harpoon cleanup", errors);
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
	}

	private readonly LocalSession s;

	private readonly HarpoonBackend backend;

	private readonly Dictionary<object, Row> rows = new Dictionary<object, Row>(ReferenceComparer<object>.Instance);

	private readonly List<KeyValuePair<object, Row>> maintenance = new List<KeyValuePair<object, Row>>();

	private bool maintaining;

	private bool native;

	internal string LastError = "";

	internal bool Native => native;

	internal PartyHarpoons(LocalSession s)
		: this(s, new NativeBackend())
	{
	}

	internal PartyHarpoons(LocalSession s, HarpoonBackend backend)
	{
		this.s = s;
		this.backend = backend;
	}

	private bool Eligible(PlayerSlot p)
	{
		return PartySwitches.Eligible(s, p);
	}

	private Row Get(object ring)
	{
		if (rows.TryGetValue(ring, out Row value))
		{
			return value;
		}
		value = new Row();
		rows.Add(ring, value);
		if (backend.Occupied(ring) && Eligible(s.Primary))
		{
			value.Riders[0] = s.Primary.Handle;
		}
		return value;
	}

	private bool Current(Row row, int i)
	{
		ActorHandle? actorHandle = row.Riders[i];
		if (actorHandle.HasValue)
		{
			ActorHandle valueOrDefault = actorHandle.GetValueOrDefault();
			if (valueOrDefault == s.Slots[i].Handle)
			{
				return Eligible(s.Slots[i]);
			}
		}
		return false;
	}

	private int Count(Row row)
	{
		int num = 0;
		for (int i = 0; i < 8; i++)
		{
			if (Current(row, i))
			{
				num++;
			}
		}
		return num;
	}

	internal bool Touch(object ring, PlayerSlot p, bool enter)
	{
		if (native)
		{
			return true;
		}
		Row row = Get(ring);
		bool flag = backend.Occupied(ring);
		if (enter)
		{
			if (!Eligible(p) || !backend.Engageable(ring))
			{
				return false;
			}
			row.Riders[p.Index] = p.Handle;
		}
		else
		{
			ActorHandle? actorHandle = row.Riders[p.Index];
			if (actorHandle.HasValue)
			{
				ActorHandle valueOrDefault = actorHandle.GetValueOrDefault();
				if (valueOrDefault == p.Handle)
				{
					row.Riders[p.Index] = null;
				}
			}
		}
		bool flag2 = Count(row) > 0;
		if (!enter)
		{
			if (flag)
			{
				return !flag2;
			}
			return false;
		}
		return !flag & flag2;
	}

	internal Action? Completion(object ring, Action? callback, bool personal = true)
	{
		if (callback == null)
		{
			return null;
		}
		Row row = Get(ring);
		return () =>
		{
			if (backend.Active(ring) && rows.TryGetValue(ring, out Row value) && value == row)
			{
				List<ActorHandle> list = new List<ActorHandle>(8);
				for (int i = 0; i < 8; i++)
				{
					if (Current(row, i))
					{
						list.Add(s.Slots[i].Handle);
					}
				}
				backend.Occupied(ring, list.Count > 0);
				PlayerSlot slot = ((list.Count > 0) ? s.Slots[list[0].Slot] : s.Primary);
				using (s.Context.Enter(slot))
				{
					callback();
				}
				int num = 1;
				while (personal && num < list.Count)
				{
					ActorHandle actorHandle = list[num];
					PlayerSlot playerSlot = s.Slots[actorHandle.Slot];
					if (rows.TryGetValue(ring, out value) && value == row && !(playerSlot.Handle != actorHandle) && Current(row, playerSlot.Index))
					{
						using (s.Context.Enter(playerSlot))
						{
							backend.Impact(playerSlot);
						}
					}
					num++;
				}
			}
		};
	}

	internal void Impact(object ring)
	{
		if (!backend.Active(ring) || !rows.TryGetValue(ring, out Row value))
		{
			return;
		}
		ActorHandle?[] array = new ActorHandle?[8];
		Array.Copy(value.Riders, array, 8);
		for (int i = 0; i < 8; i++)
		{
			ActorHandle? actorHandle = array[i];
			if (!actorHandle.HasValue)
			{
				continue;
			}
			ActorHandle valueOrDefault = actorHandle.GetValueOrDefault();
			if (!(s.Slots[i].Handle == valueOrDefault) || !Current(value, i) || !rows.TryGetValue(ring, out Row value2) || value2 != value)
			{
				continue;
			}
			try
			{
				using (s.Context.Enter(s.Slots[i]))
				{
					backend.Impact(s.Slots[i]);
				}
			}
			catch (Exception ex)
			{
				LastError = ex.ToString();
			}
		}
	}

	internal Action SharedRelease(object ring)
	{
		Row row = Get(ring);
		return () =>
		{
			if (!rows.TryGetValue(ring, out Row value) || row != value)
			{
				return;
			}
			try
			{
				backend.Finished(ring);
			}
			catch (Exception ex)
			{
				LastError = ex.ToString();
			}
		};
	}

	private void Reconcile(object ring, Row row)
	{
		for (int i = 0; i < 8; i++)
		{
			if (!Current(row, i))
			{
				row.Riders[i] = null;
			}
		}
		if (Count(row) != 0 || !backend.Occupied(ring))
		{
			return;
		}
		native = true;
		try
		{
			using (s.Context.Enter(s.Primary))
			{
				backend.Leave(ring);
			}
		}
		finally
		{
			native = false;
		}
	}

	internal void Retire(PlayerSlot p)
	{
		KeyValuePair<object, Row>[] array = rows.ToArray();
		for (int i = 0; i < array.Length; i++)
		{
			KeyValuePair<object, Row> keyValuePair = array[i];
			if (keyValuePair.Value.Riders[p.Index] == p.Handle)
			{
				keyValuePair.Value.Riders[p.Index] = null;
			}
			try
			{
				if (backend.Active(keyValuePair.Key))
				{
					Reconcile(keyValuePair.Key, keyValuePair.Value);
				}
			}
			catch (Exception ex)
			{
				LastError = ex.ToString();
			}
		}
	}

	internal void Tick()
	{
		if (maintaining || rows.Count == 0)
		{
			return;
		}
		maintaining = true;
		try
		{
			maintenance.Clear();
			maintenance.AddRange(rows);
			foreach (KeyValuePair<object, Row> item in maintenance)
			{
				try
				{
					if (rows.TryGetValue(item.Key, out Row value) && value == item.Value)
					{
						if (!backend.Active(item.Key))
						{
							Disable(item.Key);
						}
						else
						{
							Reconcile(item.Key, value);
						}
					}
				}
				catch (Exception ex)
				{
					LastError = ex.ToString();
				}
			}
		}
		finally
		{
			maintenance.Clear();
			maintaining = false;
		}
	}

	internal void Disable(object ring)
	{
		if (rows.Remove(ring))
		{
			try
			{
				backend.Reset(ring);
			}
			catch (Exception ex)
			{
				LastError = ex.ToString();
			}
		}
	}

	internal void Clear()
	{
		object[] array = rows.Keys.ToArray();
		foreach (object ring in array)
		{
			Disable(ring);
		}
	}

	internal object Snapshot()
	{
		return new
		{
			rings = rows.Count,
			riders = ((IEnumerable<Row>)rows.Values).Sum((Func<Row, int>)Count),
			error = LastError
		};
	}
}
