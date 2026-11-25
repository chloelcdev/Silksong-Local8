using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyTriggers
{
	private sealed class Row
	{
		internal bool Removed;

		internal readonly Dictionary<object, ActorHandle> Owners = new Dictionary<object, ActorHandle>(ReferenceComparer<object>.Instance);
	}

	private sealed class NativeBackend : TriggerBackend
	{
		private readonly LocalSession s;

		private static readonly FieldAccess.InstanceField<TriggerEnterEvent, List<Collider2D>?> In = FieldAccess.Instance<TriggerEnterEvent, List<Collider2D>>("enteredWhileInactive");

		private static readonly FieldAccess.InstanceField<TriggerEnterEvent, List<Collider2D>?> Out = FieldAccess.Instance<TriggerEnterEvent, List<Collider2D>>("exitedWhileDelayed");

		private static readonly FieldAccess.InstanceField<TriggerEnterEvent, bool> IsActive = FieldAccess.Instance<TriggerEnterEvent, bool>("active");

		private static readonly FieldAccess.InstanceField<TriggerEnterEvent, bool> Delaying = FieldAccess.Instance<TriggerEnterEvent, bool>("isDelayingProcessList");

		private static readonly FieldAccess.InstanceField<TriggerEnterEvent, Coroutine?> Routine = FieldAccess.Instance<TriggerEnterEvent, Coroutine>("delayRoutine");

		private static readonly FieldAccess.InstanceField<TriggerEnterEvent, HeroController?> Hero = FieldAccess.Instance<TriggerEnterEvent, HeroController>("hc");

		private static readonly Func<TriggerEnterEvent, IEnumerator> WaitRoutine = (Func<TriggerEnterEvent, IEnumerator>)Delegate.CreateDelegate(typeof(Func<TriggerEnterEvent, IEnumerator>), typeof(TriggerEnterEvent).GetMethod("WaitForNotDelayed", BindingFlags.Instance | BindingFlags.NonPublic));

		internal override bool Blocked
		{
			get
			{
				if (!s.PanelOpen && !s.Inventory.Active && !s.Manager.isPaused && !s.Manager.IsInSceneTransition)
				{
					return Time.timeScale <= Mathf.Epsilon;
				}
				return true;
			}
		}

		internal NativeBackend(LocalSession s)
		{
			this.s = s;
		}

		internal override bool Alive(object target)
		{
			if (target is TriggerEnterEvent triggerEnterEvent && (bool)triggerEnterEvent && triggerEnterEvent.enabled)
			{
				return triggerEnterEvent.gameObject.activeInHierarchy;
			}
			return false;
		}

		internal override bool Active(object target)
		{
			return IsActive.Get((TriggerEnterEvent)target);
		}

		internal override bool ContactAlive(object contact)
		{
			if (contact is Collider2D collider2D)
			{
				return collider2D;
			}
			return false;
		}

		internal override PlayerSlot? Owner(object contact)
		{
			return s.Resolve(contact);
		}

		internal override bool Rejected(object contact)
		{
			if (contact is Collider2D collider2D && (bool)collider2D)
			{
				return s.RetiredSource(collider2D.gameObject);
			}
			return false;
		}

		internal override bool GroundGate(object target)
		{
			return ((TriggerEnterEvent)target).DelayUpdateGrounded;
		}

		internal override bool Grounded(PlayerSlot player)
		{
			return player.Hero.cState.onGround;
		}

		internal override bool NativeGrounded(object target)
		{
			return Hero.Get((TriggerEnterEvent)target)?.cState.onGround ?? false;
		}

		internal override IList? Entered(object target)
		{
			return In.Get((TriggerEnterEvent)target);
		}

		internal override IList? Exited(object target)
		{
			return Out.Get((TriggerEnterEvent)target);
		}

		internal override bool Waiting(object target)
		{
			return Routine.Get((TriggerEnterEvent)target) != null;
		}

		internal override void Schedule(object target)
		{
			TriggerEnterEvent triggerEnterEvent = (TriggerEnterEvent)target;
			Routine.Set(triggerEnterEvent, triggerEnterEvent.StartCoroutine(WaitRoutine(triggerEnterEvent)));
		}

		internal override void Cancel(object target)
		{
			TriggerEnterEvent triggerEnterEvent = (TriggerEnterEvent)target;
			if (!triggerEnterEvent)
			{
				return;
			}
			try
			{
				Coroutine coroutine = Routine.Get(triggerEnterEvent);
				if (coroutine != null)
				{
					triggerEnterEvent.StopCoroutine(coroutine);
				}
			}
			finally
			{
				Routine.Set(triggerEnterEvent, null);
				Delaying.Set(triggerEnterEvent, value: false);
				In.Get(triggerEnterEvent)?.Clear();
				Out.Get(triggerEnterEvent)?.Clear();
			}
		}
	}

	private readonly LocalSession s;

	private readonly TriggerBackend backend;

	private readonly Dictionary<object, Row> rows = new Dictionary<object, Row>(ReferenceComparer<object>.Instance);

	internal string LastError = "";

	internal PartyTriggers(LocalSession s)
		: this(s, new NativeBackend(s))
	{
	}

	internal PartyTriggers(LocalSession s, TriggerBackend backend)
	{
		this.s = s;
		this.backend = backend;
	}

	private Row Get(object target)
	{
		if (!rows.TryGetValue(target, out Row value))
		{
			rows.Add(target, value = new Row());
		}
		return value;
	}

	internal void Observe(object target, object contact)
	{
		if (backend.Alive(target) && backend.ContactAlive(contact))
		{
			PlayerSlot playerSlot = backend.Owner(contact);
			if (playerSlot != null && s.IsCurrent(playerSlot))
			{
				Get(target).Owners[contact] = playerSlot.Handle;
			}
		}
	}

	private bool Current(Row row, object contact, out PlayerSlot? player)
	{
		player = null;
		if (!backend.ContactAlive(contact) || backend.Rejected(contact))
		{
			return false;
		}
		player = backend.Owner(contact);
		if (row.Owners.TryGetValue(contact, out var value))
		{
			if (player != null && player.Handle == value && s.IsCurrent(player) && player.Requested)
			{
				return player.Ready;
			}
			return false;
		}
		if (player != null)
		{
			if (!s.IsCurrent(player) || !player.Requested || !player.Ready)
			{
				return false;
			}
			row.Owners[contact] = player.Handle;
		}
		return true;
	}

	private bool Ready(object target, PlayerSlot? player, bool exit)
	{
		if (backend.Blocked)
		{
			return false;
		}
		if (player == null)
		{
			if (backend.GroundGate(target))
			{
				return backend.NativeGrounded(target);
			}
			return true;
		}
		if (!exit && (player.Down || player.Suspended || !player.Connected || player.WaitingForExit || player.Error.Length > 0 || player.Data.health <= 0))
		{
			return false;
		}
		if (backend.GroundGate(target))
		{
			return backend.Grounded(player);
		}
		return true;
	}

	internal bool Delay(object target, out bool delayed)
	{
		delayed = false;
		object current = ContactOrigin.Current;
		if (current != null && backend.ContactAlive(current))
		{
			PlayerSlot playerSlot = backend.Owner(current);
			if (playerSlot != null && s.IsCurrent(playerSlot))
			{
				delayed = backend.Blocked || (backend.GroundGate(target) && !backend.Grounded(playerSlot));
				return true;
			}
		}
		if (!rows.TryGetValue(target, out Row row))
		{
			return false;
		}
		bool pending = false;
		bool ready = false;
		Scan(backend.Entered(target), exit: false);
		Scan(backend.Exited(target), exit: true);
		delayed = backend.Blocked || (pending && !ready);
		return true;
		void Scan(IList? list, bool exit)
		{
			if (list != null)
			{
				for (int i = 0; i < list.Count; i++)
				{
					object obj = list[i];
					if (obj != null && Current(row, obj, out PlayerSlot player))
					{
						pending = true;
						if (Ready(target, player, exit))
						{
							ready = true;
						}
					}
				}
			}
		}
	}

	internal bool Process(object target, IList? list, Action<object> callback)
	{
		if (list == null || !backend.Alive(target))
		{
			return false;
		}
		if (!rows.TryGetValue(target, out Row value))
		{
			bool flag = false;
			foreach (object item in list)
			{
				if (item != null && backend.Owner(item) != null)
				{
					flag = true;
					break;
				}
			}
			if (!flag)
			{
				return false;
			}
			value = Get(target);
		}
		bool exit = list == backend.Exited(target);
		object[] array = new object[list.Count];
		list.CopyTo(array, 0);
		ActorHandle?[] array2 = new ActorHandle?[array.Length];
		for (int i = 0; i < array.Length; i++)
		{
			object obj = array[i];
			if (obj != null)
			{
				array2[i] = (value.Owners.TryGetValue(obj, out var value2) ? new ActorHandle?(value2) : backend.Owner(obj)?.Handle);
			}
		}
		list.Clear();
		HashSet<object> hashSet = new HashSet<object>(ReferenceComparer<object>.Instance);
		for (int j = 0; j < array.Length && !value.Removed; j++)
		{
			object obj2 = array[j];
			if (obj2 == null || !hashSet.Add(obj2) || !Current(value, obj2, out PlayerSlot player))
			{
				continue;
			}
			bool num;
			if (!array2[j].HasValue)
			{
				num = player != null;
			}
			else
			{
				if (player == null)
				{
					continue;
				}
				num = player.Handle != array2[j].Value;
			}
			if (num)
			{
				continue;
			}
			if (!Ready(target, player, exit))
			{
				if (!list.Contains(obj2))
				{
					list.Add(obj2);
				}
				continue;
			}
			try
			{
				using (ContactOrigin.Enter(obj2))
				{
					if (player == null)
					{
						callback(obj2);
						continue;
					}
					using (s.Context.Enter(player))
					{
						callback(obj2);
					}
				}
			}
			catch
			{
				for (int k = j + 1; k < array.Length && !value.Removed; k++)
				{
					object obj4 = array[k];
					if (obj4 == null || !backend.ContactAlive(obj4))
					{
						continue;
					}
					PlayerSlot playerSlot = backend.Owner(obj4);
					bool num2;
					if (!array2[k].HasValue)
					{
						num2 = playerSlot != null;
					}
					else
					{
						if (playerSlot == null)
						{
							continue;
						}
						num2 = playerSlot.Handle != array2[k].Value;
					}
					if (!num2 && !list.Contains(obj4))
					{
						list.Add(obj4);
					}
				}
				throw;
			}
		}
		return true;
	}

	private void Prune(Row row, IList? list)
	{
		if (list == null)
		{
			return;
		}
		for (int num = list.Count - 1; num >= 0; num--)
		{
			object obj = list[num];
			if (obj == null || !Current(row, obj, out PlayerSlot _))
			{
				list.RemoveAt(num);
			}
		}
	}

	internal void Tick()
	{
		KeyValuePair<object, Row>[] array = rows.ToArray();
		for (int i = 0; i < array.Length; i++)
		{
			KeyValuePair<object, Row> keyValuePair = array[i];
			try
			{
				object key = keyValuePair.Key;
				Row value = keyValuePair.Value;
				if (!backend.Alive(key))
				{
					Forget(key);
					continue;
				}
				IList list = backend.Entered(key);
				IList list2 = backend.Exited(key);
				Prune(value, list);
				Prune(value, list2);
				object[] array2 = value.Owners.Keys.ToArray();
				foreach (object obj in array2)
				{
					if ((list == null || !list.Contains(obj)) && (list2 == null || !list2.Contains(obj)))
					{
						value.Owners.Remove(obj);
					}
				}
				bool flag = (list != null && list.Count > 0) || (list2 != null && list2.Count > 0);
				if (!flag && !backend.Waiting(key))
				{
					Forget(key);
				}
				else if (flag && backend.Active(key) && !backend.Waiting(key) && !backend.Blocked)
				{
					backend.Schedule(key);
				}
			}
			catch (Exception ex)
			{
				LastError = ex.ToString();
				s.Trace?.Record("trigger-error", LastError);
			}
		}
	}

	internal void Retire(PlayerSlot player)
	{
		KeyValuePair<object, Row>[] array = rows.ToArray();
		for (int i = 0; i < array.Length; i++)
		{
			KeyValuePair<object, Row> keyValuePair = array[i];
			Row value = keyValuePair.Value;
			IList[] array2 = new IList[2]
			{
				backend.Entered(keyValuePair.Key),
				backend.Exited(keyValuePair.Key)
			};
			foreach (IList list in array2)
			{
				if (list == null)
				{
					continue;
				}
				for (int num = list.Count - 1; num >= 0; num--)
				{
					object obj = list[num];
					if (obj != null && value.Owners.TryGetValue(obj, out var value2) && value2 == player.Handle)
					{
						list.RemoveAt(num);
					}
				}
			}
			object[] array3 = (from p in value.Owners
				where p.Value == player.Handle
				select p.Key).ToArray();
			foreach (object key in array3)
			{
				value.Owners.Remove(key);
			}
		}
	}

	internal void Forget(object target)
	{
		if (rows.TryGetValue(target, out Row value))
		{
			value.Removed = true;
			rows.Remove(target);
		}
	}

	internal void Clear()
	{
		KeyValuePair<object, Row>[] array = rows.ToArray();
		KeyValuePair<object, Row>[] array2 = array;
		foreach (KeyValuePair<object, Row> keyValuePair in array2)
		{
			keyValuePair.Value.Removed = true;
		}
		rows.Clear();
		List<Exception> list = null;
		array2 = array;
		for (int i = 0; i < array2.Length; i++)
		{
			KeyValuePair<object, Row> keyValuePair2 = array2[i];
			try
			{
				backend.Cancel(keyValuePair2.Key);
			}
			catch (Exception item)
			{
				(list ?? (list = new List<Exception>())).Add(item);
			}
		}
		LastError = "";
		if (list != null)
		{
			throw new AggregateException("Local8 deferred trigger cleanup", list);
		}
	}

	internal object Snapshot()
	{
		return new
		{
			tracked = rows.Count,
			queued = rows.Sum((KeyValuePair<object, Row> p) => (backend.Entered(p.Key)?.Count ?? 0) + (backend.Exited(p.Key)?.Count ?? 0)),
			error = LastError
		};
	}
}
