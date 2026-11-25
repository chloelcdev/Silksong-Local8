using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyPlatforms
{
	private sealed class Cell
	{
		internal ActorHandle Handle;

		internal bool Landed;

		internal bool Tracking;

		internal ulong Order;

		internal readonly HashSet<object> Contacts = new HashSet<object>(ReferenceComparer<object>.Instance);
	}

	private sealed class Row
	{
		internal readonly Cell[] Cells = (from _ in Enumerable.Range(0, 8)
			select new Cell()).ToArray();
	}

	private sealed class Attachment
	{
		internal readonly ActorHandle Actor;

		internal readonly object Platform;

		internal readonly object Target;

		internal readonly object? Previous;

		internal readonly int Interpolation;

		internal Attachment(PlayerSlot p, object platform, object target, object? previous, int interpolation)
		{
			Actor = p.Handle;
			Platform = platform;
			Target = target;
			Previous = previous;
			Interpolation = interpolation;
		}
	}

	private readonly struct Pair : IEquatable<Pair>
	{
		internal readonly object Body;

		internal readonly object Platform;

		internal Pair(object body, object platform)
		{
			Body = body;
			Platform = platform;
		}

		public bool Equals(Pair p)
		{
			if (Body == p.Body)
			{
				return Platform == p.Platform;
			}
			return false;
		}

		public override bool Equals(object? p)
		{
			if (p is Pair p2)
			{
				return Equals(p2);
			}
			return false;
		}

		public override int GetHashCode()
		{
			return (RuntimeHelpers.GetHashCode(Body) * 397) ^ RuntimeHelpers.GetHashCode(Platform);
		}
	}

	private sealed class NativeBackend : PlatformBackend
	{
		private readonly LocalSession s;

		private static readonly FieldAccess.InstanceField<HeroPlatformStick, TrackTriggerObjects?> Tracker = FieldAccess.Instance<HeroPlatformStick, TrackTriggerObjects>("insideTracker");

		private static readonly FieldAccess.InstanceField<HeroPlatformStick, bool> Inactive = FieldAccess.Instance<HeroPlatformStick, bool>("isInactive");

		private static readonly FieldAccess.InstanceField<HeroPlatformStick, bool> Touching = FieldAccess.Instance<HeroPlatformStick, bool>("isForcedTouching");

		private static readonly FieldAccess.InstanceField<HeroPlatformStick, bool> WasInside = FieldAccess.Instance<HeroPlatformStick, bool>("wasInside");

		private static readonly FieldAccess.InstanceField<ManualLift, SimpleButton?> Left = FieldAccess.Instance<ManualLift, SimpleButton>("buttonLeft");

		private static readonly FieldAccess.InstanceField<ManualLift, SimpleButton?> Right = FieldAccess.Instance<ManualLift, SimpleButton>("buttonRight");

		private static readonly FieldAccess.InstanceField<HeroPlatformCollisionSplit, Collider2D?> Other = FieldAccess.Instance<HeroPlatformCollisionSplit, Collider2D>("othersPlatform");

		internal NativeBackend(LocalSession s)
		{
			this.s = s;
		}

		internal override bool Active(object platform)
		{
			if (platform is Behaviour behaviour && (bool)behaviour)
			{
				return behaviour.isActiveAndEnabled;
			}
			return false;
		}

		internal override bool Moving(object platform)
		{
			return !Inactive.Get((HeroPlatformStick)platform);
		}

		internal override bool HasTracker(object platform)
		{
			return Tracker.Get((HeroPlatformStick)platform);
		}

		internal override bool Inside(object platform, PlayerSlot p)
		{
			TrackTriggerObjects trackTriggerObjects = Tracker.Get((HeroPlatformStick)platform);
			if (!trackTriggerObjects)
			{
				return false;
			}
			foreach (GameObject insideGameObject in trackTriggerObjects.InsideGameObjects)
			{
				if ((bool)insideGameObject && insideGameObject.layer == 9 && s.Resolve(insideGameObject) == p && insideGameObject.GetComponentInParent<HeroController>() == p.Hero)
				{
					return true;
				}
			}
			return false;
		}

		internal override bool Forced(object platform, PlayerSlot p)
		{
			HeroPlatformStick heroPlatformStick = (HeroPlatformStick)platform;
			if (!Touching.Get(heroPlatformStick))
			{
				return false;
			}
			ManualLift componentInParent = heroPlatformStick.GetComponentInParent<ManualLift>();
			if (!componentInParent)
			{
				return false;
			}
			SimpleButton simpleButton = Left.Get(componentInParent);
			SimpleButton simpleButton2 = Right.Get(componentInParent);
			if (!simpleButton || !s.Switches.Contains(simpleButton, p))
			{
				if ((bool)simpleButton2)
				{
					return s.Switches.Contains(simpleButton2, p);
				}
				return false;
			}
			return true;
		}

		internal override bool Grounded(PlayerSlot p)
		{
			return p.Hero.cState.onGround;
		}

		internal override bool LegacyInside(object platform, PlayerSlot p)
		{
			HeroPlatformStick heroPlatformStick = (HeroPlatformStick)platform;
			if (!WasInside.Get(heroPlatformStick) || !p.Hero)
			{
				return false;
			}
			Collider2D component = p.Hero.GetComponent<Collider2D>();
			Collider2D component2 = heroPlatformStick.GetComponent<Collider2D>();
			if ((bool)component && (bool)component2)
			{
				return component.IsTouching(component2);
			}
			return false;
		}

		internal override object? Target(object platform)
		{
			return ((HeroPlatformStick)platform).SetParent;
		}

		internal override object? Parent(PlayerSlot p)
		{
			return p.Hero.transform.parent;
		}

		internal override void Parent(PlayerSlot p, object? parent)
		{
			p.Hero.SetHeroParent((parent is Transform transform && (bool)transform) ? transform : null);
		}

		internal override int Interpolation(PlayerSlot p)
		{
			return (int)p.Hero.Body.interpolation;
		}

		internal override void Interpolation(PlayerSlot p, int value)
		{
			p.Hero.Body.interpolation = (RigidbodyInterpolation2D)value;
		}

		internal override bool BodyAlive(PlayerSlot p)
		{
			if ((bool)p.Hero)
			{
				return p.Hero.Body;
			}
			return false;
		}

		internal override object? BodyCollider(PlayerSlot p)
		{
			if (!p.Hero)
			{
				return null;
			}
			return p.Hero.GetComponent<Collider2D>();
		}

		internal override object? Others(object split)
		{
			if (!(split is HeroPlatformCollisionSplit heroPlatformCollisionSplit) || !heroPlatformCollisionSplit)
			{
				return null;
			}
			Collider2D collider2D = Other.Get(heroPlatformCollisionSplit);
			if (!collider2D)
			{
				return null;
			}
			return collider2D;
		}

		internal override bool ColliderAlive(object collider)
		{
			if (collider is Collider2D collider2D && (bool)collider2D && collider2D.enabled)
			{
				return collider2D.gameObject.activeInHierarchy;
			}
			return false;
		}

		internal override bool ColliderExists(object collider)
		{
			if (collider is Collider2D collider2D)
			{
				return collider2D;
			}
			return false;
		}

		internal override bool Ignored(object body, object platform)
		{
			return Physics2D.GetIgnoreCollision((Collider2D)body, (Collider2D)platform);
		}

		internal override void Ignore(object body, object platform, bool value)
		{
			Physics2D.IgnoreCollision((Collider2D)body, (Collider2D)platform, value);
		}

		internal override void Scan(PartyPlatforms owner)
		{
			HeroPlatformStick[] array = UnityEngine.Object.FindObjectsByType<HeroPlatformStick>(FindObjectsSortMode.None);
			foreach (HeroPlatformStick platform in array)
			{
				owner.Register(platform);
			}
			HeroPlatformCollisionSplit[] array2 = UnityEngine.Object.FindObjectsByType<HeroPlatformCollisionSplit>(FindObjectsSortMode.None);
			foreach (HeroPlatformCollisionSplit split in array2)
			{
				owner.RegisterSplit(split);
			}
		}
	}

	private readonly LocalSession s;

	private readonly PlatformBackend backend;

	private readonly Dictionary<object, Row> rows = new Dictionary<object, Row>(ReferenceComparer<object>.Instance);

	private readonly HashSet<object> splits = new HashSet<object>(ReferenceComparer<object>.Instance);

	private readonly Attachment?[] attached = new Attachment[8];

	private readonly Dictionary<Pair, bool> ignores = new Dictionary<Pair, bool>();

	private readonly Dictionary<Pair, ActorHandle> wanted = new Dictionary<Pair, ActorHandle>();

	private readonly HashSet<Pair> sleeping = new HashSet<Pair>();

	private readonly HashSet<ActorHandle> retired = new HashSet<ActorHandle>();

	private ulong order;

	private ulong epoch;

	private bool scanned;

	private bool clearing;

	private bool updating;

	private bool again;

	private bool syncing;

	private bool resync;

	internal string LastError = "";

	internal PartyPlatforms(LocalSession s)
		: this(s, new NativeBackend(s))
	{
	}

	internal PartyPlatforms(LocalSession s, PlatformBackend backend)
	{
		this.s = s;
		this.backend = backend;
	}

	private Row Get(object platform)
	{
		if (!rows.TryGetValue(platform, out Row value))
		{
			rows.Add(platform, value = new Row());
		}
		return value;
	}

	internal void Register(object platform)
	{
		if (clearing)
		{
			return;
		}
		Row row = Get(platform);
		PlayerSlot primary = s.Primary;
		Cell cell = row.Cells[0];
		if (cell.Contacts.Count == 0 && PartySwitches.Eligible(s, primary) && !backend.HasTracker(platform) && backend.LegacyInside(platform, primary))
		{
			object obj = backend.BodyCollider(primary);
			if (obj != null)
			{
				cell.Handle = primary.Handle;
				cell.Contacts.Add(obj);
				cell.Landed = backend.Grounded(primary);
				cell.Order = ++order;
			}
		}
	}

	internal void RegisterSplit(object split)
	{
		if (!clearing)
		{
			splits.Add(split);
		}
	}

	internal void Contact(object platform, PlayerSlot p, object collider, bool exit, bool fromAbove)
	{
		if (clearing)
		{
			return;
		}
		Cell cell = Get(platform).Cells[p.Index];
		if (cell.Handle != p.Handle)
		{
			cell.Handle = p.Handle;
			cell.Contacts.Clear();
			cell.Landed = (cell.Tracking = false);
			cell.Order = 0uL;
		}
		if (exit)
		{
			cell.Contacts.Remove(collider);
			if (cell.Contacts.Count == 0)
			{
				cell.Landed = false;
			}
		}
		else if (fromAbove && PartySwitches.Eligible(s, p) && cell.Contacts.Add(collider) && cell.Contacts.Count == 1)
		{
			cell.Order = ++order;
			cell.Landed = backend.Grounded(p);
		}
		Refresh();
	}

	internal void Changed(object platform)
	{
		Register(platform);
		Refresh();
	}

	private bool Holds(object platform, Row row, PlayerSlot p, out ulong priority)
	{
		Cell cell = row.Cells[p.Index];
		priority = cell.Order;
		if (!backend.Active(platform) || !backend.Moving(platform))
		{
			return false;
		}
		if (backend.HasTracker(platform))
		{
			bool flag = backend.Inside(platform, p) || backend.Forced(platform, p);
			if (cell.Handle != p.Handle)
			{
				cell.Handle = p.Handle;
				cell.Tracking = false;
				cell.Order = 0uL;
			}
			if (flag && !cell.Tracking)
			{
				cell.Order = ++order;
			}
			cell.Tracking = flag;
			priority = cell.Order;
			return flag;
		}
		int num;
		if (cell.Handle == p.Handle)
		{
			num = ((cell.Contacts.Count > 0) ? 1 : 0);
			if (num != 0 && !cell.Landed && backend.Grounded(p))
			{
				cell.Landed = true;
			}
		}
		else
		{
			num = 0;
		}
		if (num == 0 || !cell.Landed)
		{
			return backend.Forced(platform, p);
		}
		return true;
	}

	private void Release(PlayerSlot p)
	{
		Attachment attachment = attached[p.Index];
		attached[p.Index] = null;
		if (attachment == null || attachment.Actor != p.Handle || !s.IsCurrent(p) || !backend.BodyAlive(p) || backend.Parent(p) != attachment.Target)
		{
			return;
		}
		using (s.Context.Enter(p))
		{
			backend.Parent(p, attachment.Previous);
			if (backend.Interpolation(p) == 0)
			{
				backend.Interpolation(p, attachment.Interpolation);
			}
		}
	}

	private void UpdateActor(PlayerSlot p)
	{
		bool flag = PartySwitches.Eligible(s, p) && !retired.Contains(p.Handle) && backend.BodyAlive(p);
		object obj = null;
		object obj2 = null;
		ulong num = 0uL;
		if (flag)
		{
			KeyValuePair<object, Row>[] array = rows.ToArray();
			for (int i = 0; i < array.Length; i++)
			{
				KeyValuePair<object, Row> keyValuePair = array[i];
				if (Holds(keyValuePair.Key, keyValuePair.Value, p, out var priority) && priority >= num)
				{
					object obj3 = backend.Target(keyValuePair.Key);
					if (obj3 != null)
					{
						obj = keyValuePair.Key;
						obj2 = obj3;
						num = priority;
					}
				}
			}
		}
		Attachment attachment = attached[p.Index];
		if (attachment != null && attachment.Actor == p.Handle && attachment.Platform == obj && attachment.Target == obj2)
		{
			return;
		}
		Release(p);
		if (obj == null || obj2 == null || !flag || !PartySwitches.Eligible(s, p) || !rows.ContainsKey(obj) || !backend.Active(obj))
		{
			return;
		}
		object obj4 = backend.Parent(p);
		int num2 = backend.Interpolation(p);
		if (obj4 == obj2)
		{
			obj4 = null;
			if (num2 == 0)
			{
				num2 = 1;
			}
		}
		Attachment attachment2 = new Attachment(p, obj, obj2, obj4, num2);
		attached[p.Index] = attachment2;
		ulong num3 = epoch;
		try
		{
			using (s.Context.Enter(p))
			{
				backend.Parent(p, obj2);
				if (num3 == epoch && attached[p.Index] == attachment2 && s.IsCurrent(p))
				{
					backend.Interpolation(p, 0);
				}
			}
		}
		catch
		{
			Release(p);
			throw;
		}
	}

	internal void Refresh()
	{
		if (clearing)
		{
			return;
		}
		if (updating)
		{
			again = true;
			return;
		}
		updating = true;
		try
		{
			for (int i = 0; i < 2; i++)
			{
				again = false;
				PlayerSlot[] slots = s.Slots;
				foreach (PlayerSlot p in slots)
				{
					try
					{
						UpdateActor(p);
					}
					catch (Exception ex)
					{
						LastError = ex.ToString();
					}
				}
				if (!again)
				{
					break;
				}
			}
		}
		finally
		{
			updating = false;
		}
	}

	internal void Disable(object platform)
	{
		rows.Remove(platform);
		Refresh();
	}

	private void Restore(Pair pair, bool owned)
	{
		if (owned && backend.ColliderAlive(pair.Body) && backend.ColliderAlive(pair.Platform) && backend.Ignored(pair.Body, pair.Platform))
		{
			backend.Ignore(pair.Body, pair.Platform, value: false);
		}
	}

	internal void SyncSplits(ActorHandle excluded = default(ActorHandle))
	{
		if (excluded.Session != Guid.Empty)
		{
			retired.Add(excluded);
		}
		if (clearing)
		{
			return;
		}
		if (syncing)
		{
			resync = true;
			return;
		}
		syncing = true;
		try
		{
			ulong num = epoch;
			for (int i = 0; i < 2; i++)
			{
				resync = false;
				SyncSplitPairs(num);
				if (epoch != num || !resync)
				{
					break;
				}
			}
		}
		finally
		{
			syncing = false;
		}
	}

	private void SyncSplitPairs(ulong before)
	{
		wanted.Clear();
		object[] array = splits.ToArray();
		foreach (object obj in array)
		{
			object obj2 = backend.Others(obj);
			if (obj2 == null || !backend.ColliderExists(obj2))
			{
				splits.Remove(obj);
				continue;
			}
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				if (!retired.Contains(playerSlot.Handle) && s.IsCurrent(playerSlot) && (playerSlot.Ready || playerSlot.Initializing))
				{
					object obj3 = backend.BodyCollider(playerSlot);
					if (obj3 != null && backend.ColliderExists(obj3))
					{
						wanted[new Pair(obj3, obj2)] = playerSlot.Handle;
					}
				}
			}
		}
		KeyValuePair<Pair, bool>[] array2 = ignores.ToArray();
		for (int i = 0; i < array2.Length; i++)
		{
			KeyValuePair<Pair, bool> keyValuePair = array2[i];
			if (!wanted.ContainsKey(keyValuePair.Key))
			{
				ignores.Remove(keyValuePair.Key);
				sleeping.Remove(keyValuePair.Key);
				Restore(keyValuePair.Key, keyValuePair.Value);
				if (epoch != before)
				{
					return;
				}
			}
		}
		sleeping.RemoveWhere((Pair p) => !wanted.ContainsKey(p));
		KeyValuePair<Pair, ActorHandle>[] array3 = wanted.ToArray();
		for (int i = 0; i < array3.Length; i++)
		{
			KeyValuePair<Pair, ActorHandle> keyValuePair2 = array3[i];
			Pair key = keyValuePair2.Key;
			ActorHandle value = keyValuePair2.Value;
			if (epoch != before)
			{
				break;
			}
			if (retired.Contains(value) || !s.Registry.IsCurrent(value))
			{
				continue;
			}
			if (!backend.ColliderAlive(key.Body) || !backend.ColliderAlive(key.Platform))
			{
				sleeping.Add(key);
				continue;
			}
			bool flag = sleeping.Remove(key);
			if (ignores.ContainsKey(key))
			{
				if (flag && !backend.Ignored(key.Body, key.Platform))
				{
					bool owned = ignores[key];
					backend.Ignore(key.Body, key.Platform, value: true);
					if (epoch != before)
					{
						Restore(key, owned);
						break;
					}
				}
				continue;
			}
			bool flag2 = !backend.Ignored(key.Body, key.Platform);
			if (flag2)
			{
				backend.Ignore(key.Body, key.Platform, value: true);
			}
			if (epoch != before)
			{
				Restore(key, flag2);
				break;
			}
			if (retired.Contains(value) || !s.Registry.IsCurrent(value))
			{
				Restore(key, flag2);
			}
			else
			{
				ignores.Add(key, flag2);
			}
		}
	}

	internal void Tick()
	{
		retired.RemoveWhere((ActorHandle h) => !s.Registry.IsCurrent(h));
		if (!scanned)
		{
			scanned = true;
			backend.Scan(this);
		}
		KeyValuePair<object, Row>[] array = rows.ToArray();
		for (int num = 0; num < array.Length; num++)
		{
			KeyValuePair<object, Row> keyValuePair = array[num];
			if (!backend.Active(keyValuePair.Key))
			{
				rows.Remove(keyValuePair.Key);
			}
		}
		foreach (Row value in rows.Values)
		{
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				Cell cell = value.Cells[playerSlot.Index];
				if (cell.Handle != playerSlot.Handle || !PartySwitches.Eligible(s, playerSlot))
				{
					cell.Contacts.Clear();
					cell.Landed = (cell.Tracking = false);
					cell.Order = 0uL;
				}
				else
				{
					cell.Contacts.RemoveWhere((object c) => !backend.ColliderAlive(c));
				}
			}
		}
		Refresh();
		SyncSplits();
	}

	internal void Detach(PlayerSlot p)
	{
		foreach (Row value in rows.Values)
		{
			Cell cell = value.Cells[p.Index];
			if (cell.Handle == p.Handle)
			{
				cell.Contacts.Clear();
				cell.Landed = (cell.Tracking = false);
				cell.Order = 0uL;
			}
		}
		Release(p);
	}

	internal void Retire(PlayerSlot p)
	{
		retired.Add(p.Handle);
		Detach(p);
		SyncSplits(p.Handle);
	}

	internal void Clear()
	{
		clearing = true;
		epoch++;
		try
		{
			rows.Clear();
			splits.Clear();
			scanned = false;
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot p in slots)
			{
				try
				{
					Release(p);
				}
				catch (Exception ex)
				{
					LastError = ex.ToString();
				}
			}
			KeyValuePair<Pair, bool>[] array = ignores.ToArray();
			for (int i = 0; i < array.Length; i++)
			{
				KeyValuePair<Pair, bool> keyValuePair = array[i];
				try
				{
					Restore(keyValuePair.Key, keyValuePair.Value);
				}
				catch (Exception ex2)
				{
					LastError = ex2.ToString();
				}
			}
			ignores.Clear();
			wanted.Clear();
			sleeping.Clear();
			retired.Clear();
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
			platforms = rows.Count,
			splitPlatforms = splits.Count,
			attachments = attached.Count((Attachment a) => a != null),
			collisionPairs = ignores.Count,
			error = LastError
		};
	}
}
