using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartySwitches
{
	private sealed class Cell
	{
		internal readonly object Source;

		internal readonly ActorHandle Actor;

		internal readonly bool Owned;

		internal readonly bool Synthetic;

		internal readonly ulong Order;

		internal Cell(object source, PlayerSlot? actor, bool synthetic, ulong order)
		{
			Source = source;
			Actor = actor?.Handle ?? default(ActorHandle);
			Owned = actor != null;
			Synthetic = synthetic;
			Order = order;
		}
	}

	private sealed class Row
	{
		internal readonly Dictionary<object, Cell> Contacts = new Dictionary<object, Cell>(ReferenceComparer<object>.Instance);

		internal bool Removed;
	}

	private sealed class NativeBackend : SwitchBackend
	{
		private readonly LocalSession s;

		private static readonly FieldAccess.InstanceField<PressurePlateBase, GameObject?> NativePlayer = FieldAccess.Instance<PressurePlateBase, GameObject>("player");

		private static readonly Action<PressurePlateBase, GameObject> TouchStart = (Action<PressurePlateBase, GameObject>)Delegate.CreateDelegate(typeof(Action<PressurePlateBase, GameObject>), typeof(PressurePlateBase).GetMethod("OnTouchStart", BindingFlags.Instance | BindingFlags.NonPublic));

		private static readonly Action<SimpleButton, bool> SetButton = (Action<SimpleButton, bool>)Delegate.CreateDelegate(typeof(Action<SimpleButton, bool>), typeof(SimpleButton).GetMethod("SetDepressed", BindingFlags.Instance | BindingFlags.NonPublic));

		private static readonly FieldAccess.InstanceField<SimpleButton, TriggerEnterEvent?> ButtonTrigger = FieldAccess.Instance<SimpleButton, TriggerEnterEvent>("trigger");

		private static readonly FieldAccess.InstanceField<SimpleButton, bool> ButtonDown = FieldAccess.Instance<SimpleButton, bool>("isDepressed");

		private static readonly FieldAccess.InstanceField<SimpleButton, bool> ButtonLocked = FieldAccess.Instance<SimpleButton, bool>("isLocked");

		private static readonly FieldAccess.InstanceField<SimpleButton, Coroutine?> ButtonAnimation = FieldAccess.Instance<SimpleButton, Coroutine>("animatePosRoutine");

		private static readonly FieldAccess.InstanceField<SimpleButton, Transform?> ButtonArt = FieldAccess.Instance<SimpleButton, Transform>("art");

		private static readonly FieldAccess.InstanceField<SimpleButton, Vector2> ButtonInitial = FieldAccess.Instance<SimpleButton, Vector2>("initialArtPos");

		private static readonly FieldAccess.InstanceField<SimpleButton, Vector2> ButtonOffset = FieldAccess.Instance<SimpleButton, Vector2>("artOffset");

		internal NativeBackend(LocalSession s)
		{
			this.s = s;
		}

		internal override bool Alive(object target)
		{
			if (target is UnityEngine.Object obj)
			{
				return obj;
			}
			return false;
		}

		internal override bool Enabled(object target)
		{
			if (target is Behaviour behaviour && (bool)behaviour)
			{
				return behaviour.isActiveAndEnabled;
			}
			return false;
		}

		internal override IEnumerable<(object source, object contact)> Existing(object target)
		{
			if (!(target is SimpleButton { IsDepressed: not false } simpleButton) || !s.Primary.Hero)
			{
				yield break;
			}
			TriggerEnterEvent triggerEnterEvent = ButtonTrigger.Get(simpleButton);
			Collider2D component = s.Primary.Hero.GetComponent<Collider2D>();
			if (!triggerEnterEvent || !component)
			{
				yield break;
			}
			Collider2D[] components = triggerEnterEvent.GetComponents<Collider2D>();
			foreach (Collider2D collider2D in components)
			{
				if ((bool)collider2D && component.IsTouching(collider2D))
				{
					yield return (source: component.gameObject, contact: component);
					break;
				}
			}
		}

		internal override bool ContactAlive(object contact)
		{
			if (!(contact is Collider2D collider2D))
			{
				if (contact is GameObject gameObject && (bool)gameObject)
				{
					return gameObject.activeInHierarchy;
				}
				return false;
			}
			if ((bool)collider2D && collider2D.enabled)
			{
				return collider2D.gameObject.activeInHierarchy;
			}
			return false;
		}

		internal override PlayerSlot? Owner(object source)
		{
			return s.Resolve(source);
		}

		internal override bool Rejected(object source)
		{
			if (!(source is GameObject gameObject) || !gameObject)
			{
				return true;
			}
			PlayerSlot playerSlot = s.Resolve(gameObject);
			if (playerSlot != null)
			{
				if (gameObject.layer == 9)
				{
					return gameObject.GetComponentInParent<HeroController>() != playerSlot.Hero;
				}
				return true;
			}
			return s.RetiredSource(gameObject);
		}

		internal override object? Player(object target)
		{
			if (!(target is PressurePlateBase instance))
			{
				return null;
			}
			return NativePlayer.Get(instance);
		}

		internal override void Player(object target, object? source)
		{
			if (target is PressurePlateBase instance)
			{
				NativePlayer.Set(instance, (GameObject)source);
			}
		}

		internal override void Press(object target, object source)
		{
			if (target is PressurePlateBase arg)
			{
				TouchStart(arg, (GameObject)source);
			}
			else
			{
				SetButton((SimpleButton)target, arg2: true);
			}
		}

		internal override void Release(object target)
		{
			if (target is SimpleButton arg)
			{
				SetButton(arg, arg2: false);
			}
		}

		internal override void Disable(object target)
		{
			if (!(target is SimpleButton simpleButton) || !ButtonDown.Get(simpleButton))
			{
				return;
			}
			Coroutine coroutine = ButtonAnimation.Get(simpleButton);
			try
			{
				if (coroutine != null)
				{
					simpleButton.StopCoroutine(coroutine);
				}
			}
			finally
			{
				ButtonAnimation.Set(simpleButton, null);
				ButtonDown.Set(simpleButton, value: false);
				Transform transform = ButtonArt.Get(simpleButton);
				bool flag = ButtonLocked.Get(simpleButton);
				if ((bool)transform)
				{
					Vector2 position = ButtonInitial.Get(simpleButton) + (flag ? ButtonOffset.Get(simpleButton) : Vector2.zero);
					transform.SetLocalPosition2D(position);
				}
				if (!flag)
				{
					simpleButton.DepressedChange?.Invoke(obj: false);
				}
			}
		}
	}

	private readonly LocalSession s;

	private readonly SwitchBackend backend;

	private readonly Dictionary<object, Row> rows = new Dictionary<object, Row>(ReferenceComparer<object>.Instance);

	private object? permit;

	private ulong order;

	private bool clearing;

	internal string LastError = "";

	internal PartySwitches(LocalSession s)
		: this(s, new NativeBackend(s))
	{
	}

	internal PartySwitches(LocalSession s, SwitchBackend backend)
	{
		this.s = s;
		this.backend = backend;
	}

	internal static bool Eligible(LocalSession s, PlayerSlot p)
	{
		if (s.IsCurrent(p) && p.Requested && p.Ready && p.Connected && !p.Down && !p.Suspended && !p.WaitingForExit)
		{
			PartyTransports transports = s.Transports;
			if ((transports == null || !transports.Has(p)) && p.Error.Length == 0 && p.Data.health > 0 && !s.Rescue.IsGhost(p))
			{
				HeroControllerStates cState = p.Hero.cState;
				if (cState == null || !cState.dead)
				{
					HeroControllerStates cState2 = p.Hero.cState;
					if (cState2 == null || !cState2.hazardDeath)
					{
						HeroControllerStates cState3 = p.Hero.cState;
						if (cState3 == null)
						{
							return true;
						}
						return !cState3.hazardRespawning;
					}
				}
			}
		}
		return false;
	}

	private bool Valid(Cell cell)
	{
		if (backend.Rejected(cell.Source))
		{
			return false;
		}
		PlayerSlot playerSlot = backend.Owner(cell.Source);
		if (!cell.Owned)
		{
			return playerSlot == null;
		}
		if (playerSlot != null && playerSlot.Handle == cell.Actor)
		{
			return Eligible(s, playerSlot);
		}
		return false;
	}

	private Row Get(object target)
	{
		if (rows.TryGetValue(target, out Row value))
		{
			return value;
		}
		rows.Add(target, value = new Row());
		object obj = backend.Player(target);
		if (obj != null && !backend.Rejected(obj))
		{
			PlayerSlot playerSlot = backend.Owner(obj);
			if (playerSlot == null || Eligible(s, playerSlot))
			{
				value.Contacts.Add(obj, new Cell(obj, playerSlot, synthetic: true, ++order));
			}
		}
		foreach (var item in backend.Existing(target))
		{
			if (!backend.Rejected(item.source) && backend.ContactAlive(item.contact))
			{
				PlayerSlot playerSlot2 = backend.Owner(item.source);
				if (playerSlot2 != null && Eligible(s, playerSlot2))
				{
					value.Contacts[item.contact] = new Cell(item.source, playerSlot2, synthetic: false, ++order);
				}
			}
		}
		return value;
	}

	private void Prune(Row row)
	{
		KeyValuePair<object, Cell>[] array = row.Contacts.ToArray();
		for (int i = 0; i < array.Length; i++)
		{
			KeyValuePair<object, Cell> keyValuePair = array[i];
			if (!backend.ContactAlive(keyValuePair.Key) || !Valid(keyValuePair.Value))
			{
				row.Contacts.Remove(keyValuePair.Key);
			}
		}
	}

	private void Mirror(object target, Row row)
	{
		if (row.Removed || !backend.Alive(target))
		{
			return;
		}
		object old = backend.Player(target);
		if (old != null && row.Contacts.Values.Any((Cell c) => c.Source == old))
		{
			return;
		}
		Cell cell = null;
		foreach (Cell value in row.Contacts.Values)
		{
			if (cell == null || value.Order < cell.Order)
			{
				cell = value;
			}
		}
		backend.Player(target, cell?.Source);
	}

	internal bool ConsumePress(object target)
	{
		if (permit != target)
		{
			return false;
		}
		permit = null;
		return true;
	}

	internal bool Contains(object target, PlayerSlot p)
	{
		if (rows.TryGetValue(target, out Row value))
		{
			return value.Contacts.Values.Any((Cell c) => c.Owned && c.Actor == p.Handle && Valid(c));
		}
		return false;
	}

	internal void Touch(object target, object source, object contact, bool exit)
	{
		if (clearing || !backend.Alive(target) || !backend.Enabled(target))
		{
			return;
		}
		Row row = Get(target);
		int count = row.Contacts.Count;
		Prune(row);
		bool flag = row.Contacts.Count > 0;
		KeyValuePair<object, Cell>[] array = row.Contacts.ToArray();
		for (int i = 0; i < array.Length; i++)
		{
			KeyValuePair<object, Cell> keyValuePair = array[i];
			if (keyValuePair.Value.Synthetic && keyValuePair.Value.Source == source)
			{
				row.Contacts.Remove(keyValuePair.Key);
			}
		}
		if (exit)
		{
			row.Contacts.Remove(contact);
			Mirror(target, row);
			if (count > 0 && row.Contacts.Count == 0)
			{
				Release(target, row);
			}
			return;
		}
		if (backend.Rejected(source) || !backend.ContactAlive(contact))
		{
			Mirror(target, row);
			if (count > 0 && row.Contacts.Count == 0)
			{
				Release(target, row);
			}
			return;
		}
		PlayerSlot playerSlot = backend.Owner(source);
		if (playerSlot != null && !Eligible(s, playerSlot))
		{
			Mirror(target, row);
			if (count > 0 && row.Contacts.Count == 0)
			{
				Release(target, row);
			}
			return;
		}
		bool flag2 = !flag;
		if (row.Contacts.ContainsKey(contact))
		{
			Mirror(target, row);
			return;
		}
		Cell cell = new Cell(source, playerSlot, synthetic: false, ++order);
		row.Contacts.Add(contact, cell);
		if (!flag2)
		{
			Mirror(target, row);
			return;
		}
		object obj = permit;
		permit = target;
		try
		{
			if (playerSlot == null)
			{
				backend.Press(target, source);
			}
			else
			{
				using (s.Context.Enter(playerSlot))
				{
					backend.Press(target, source);
				}
			}
		}
		catch (Exception ex)
		{
			LastError = ex.ToString();
			if (row.Contacts.TryGetValue(contact, out Cell value) && value == cell)
			{
				row.Contacts.Remove(contact);
			}
			Mirror(target, row);
			if (row.Contacts.Count == 0 && !row.Removed && backend.Alive(target))
			{
				try
				{
					backend.Disable(target);
				}
				catch (Exception ex2)
				{
					LastError = LastError + "\nCleanup: " + ex2;
				}
			}
			throw;
		}
		finally
		{
			permit = obj;
		}
		Prune(row);
		Mirror(target, row);
		if (row.Contacts.Count == 0)
		{
			Release(target, row);
		}
	}

	private void Release(object target, Row row)
	{
		if (!row.Removed && backend.Alive(target))
		{
			backend.Player(target, null);
			backend.Release(target);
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
				Row value = keyValuePair.Value;
				if (!backend.Alive(keyValuePair.Key))
				{
					rows.Remove(keyValuePair.Key);
					value.Removed = true;
					continue;
				}
				if (!backend.Enabled(keyValuePair.Key))
				{
					Disable(keyValuePair.Key);
					continue;
				}
				int count = value.Contacts.Count;
				Prune(value);
				Mirror(keyValuePair.Key, value);
				if (count > 0 && value.Contacts.Count == 0)
				{
					Release(keyValuePair.Key, value);
				}
			}
			catch (Exception ex)
			{
				LastError = ex.ToString();
			}
		}
	}

	internal void Retire(PlayerSlot p)
	{
		KeyValuePair<object, Row>[] array = rows.ToArray();
		for (int i = 0; i < array.Length; i++)
		{
			KeyValuePair<object, Row> keyValuePair = array[i];
			try
			{
				Row value = keyValuePair.Value;
				int count = value.Contacts.Count;
				KeyValuePair<object, Cell>[] array2 = value.Contacts.ToArray();
				for (int j = 0; j < array2.Length; j++)
				{
					KeyValuePair<object, Cell> keyValuePair2 = array2[j];
					if (keyValuePair2.Value.Owned && keyValuePair2.Value.Actor == p.Handle)
					{
						value.Contacts.Remove(keyValuePair2.Key);
					}
				}
				Mirror(keyValuePair.Key, value);
				if (count > 0 && value.Contacts.Count == 0)
				{
					Release(keyValuePair.Key, value);
				}
			}
			catch (Exception ex)
			{
				LastError = ex.ToString();
			}
		}
	}

	internal void Disable(object target)
	{
		if (rows.TryGetValue(target, out Row value))
		{
			rows.Remove(target);
			value.Removed = true;
			value.Contacts.Clear();
			if (backend.Alive(target))
			{
				backend.Player(target, null);
				backend.Disable(target);
			}
		}
	}

	internal void Clear()
	{
		clearing = true;
		try
		{
			KeyValuePair<object, Row>[] array = rows.ToArray();
			rows.Clear();
			KeyValuePair<object, Row>[] array2 = array;
			for (int i = 0; i < array2.Length; i++)
			{
				KeyValuePair<object, Row> keyValuePair = array2[i];
				try
				{
					bool flag = keyValuePair.Value.Contacts.Count > 0;
					keyValuePair.Value.Removed = true;
					keyValuePair.Value.Contacts.Clear();
					if (backend.Alive(keyValuePair.Key))
					{
						backend.Player(keyValuePair.Key, null);
						if (flag)
						{
							backend.Disable(keyValuePair.Key);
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
			clearing = false;
		}
	}

	internal object Snapshot()
	{
		return new
		{
			devices = rows.Count,
			contacts = rows.Values.Sum((Row r) => r.Contacts.Count),
			error = LastError
		};
	}
}
