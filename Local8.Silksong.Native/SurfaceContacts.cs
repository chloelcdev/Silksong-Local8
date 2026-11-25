using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GlobalSettings;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class SurfaceContacts
{
	private sealed class WaterCell
	{
		internal ActorHandle Handle;

		internal Collider2D? Collider;

		internal bool Inside;

		internal long Revision;

		internal readonly HashSet<int> Contacts = new HashSet<int>();
	}

	private sealed class WaterRow
	{
		internal readonly WaterCell[] Cells = (from _ in Enumerable.Range(0, 8)
			select new WaterCell()).ToArray();

		internal int Current = -1;
	}

	private sealed class ConveyorRow
	{
		internal readonly ContactOccupancy Contacts;

		internal readonly ulong[] Order = new ulong[8];

		internal ConveyorRow(IActorLifetime life)
		{
			Contacts = new ContactOccupancy(life);
		}
	}

	private sealed class WaterLease : IDisposable
	{
		private readonly SurfaceContacts owner;

		private readonly SurfaceWaterRegion region;

		private readonly WaterRow row;

		private readonly int previous;

		private readonly int index;

		private readonly ActorHandle handle;

		private readonly long revision;

		private bool disposed;

		internal WaterLease(SurfaceContacts owner, SurfaceWaterRegion region, WaterRow row, int previous, int index, ActorHandle handle, long revision)
		{
			this.owner = owner;
			this.region = region;
			this.row = row;
			this.previous = previous;
			this.index = index;
			this.handle = handle;
			this.revision = revision;
		}

		public void Dispose()
		{
			if (!disposed)
			{
				disposed = true;
				bool num = owner.waters.TryGetValue(region, out WaterRow value) && value == row;
				WaterCell waterCell = row.Cells[index];
				if (num && waterCell.Handle == handle && waterCell.Revision == revision && owner.s.Registry.IsCurrent(handle))
				{
					Capture(region, waterCell);
				}
				row.Current = previous;
				if (num)
				{
					Apply(region, row.Cells[(previous >= 0) ? previous : 0]);
					owner.Mirror(region, row);
				}
				else if (value != null)
				{
					Apply(region, value.Cells[(value.Current >= 0) ? value.Current : 0]);
					owner.Mirror(region, value);
				}
				else
				{
					WaterInside.Set(region, value: false);
					WaterCollider.Set(region, null);
				}
			}
		}
	}

	private sealed class NativeWaterBackend : SurfaceWaterBackend
	{
		private readonly LocalSession s;

		internal NativeWaterBackend(LocalSession s)
		{
			this.s = s;
		}

		internal override bool Alive(SurfaceWaterRegion region)
		{
			return region;
		}

		internal override int Id(Collider2D collider)
		{
			return collider.GetInstanceID();
		}

		internal override void Enter(SurfaceWaterRegion region, HeroController hero)
		{
			EnterNative(region, hero);
		}

		internal override void Exit(SurfaceWaterRegion region, HeroController hero)
		{
			if (!s.Bound || !s.Manager || (object)s.Manager != GameManager.UnsafeInstance || s.Manager.IsInSceneTransition || !GameCameras.SilentInstance || !region || !hero)
			{
				if ((bool)region)
				{
					WaterInside.Set(region, value: false);
				}
			}
			else
			{
				ExitNative(region, hero);
			}
		}

		internal override bool Reenter(SurfaceWaterRegion region, HeroWaterController controller, HeroController hero)
		{
			return ReentryNative(region, controller, hero);
		}

		internal override void Membership(SurfaceWaterRegion region, bool inside)
		{
			if (inside)
			{
				SurfaceContacts.NativeRegions.Get().Add(region);
			}
			else
			{
				SurfaceContacts.NativeRegions.Get().Remove(region);
			}
		}

		internal override IEnumerable<SurfaceWaterRegion> NativeRegions()
		{
			return SurfaceContacts.NativeRegions.Get().List;
		}

		internal override void Disable(PlayerSlot p)
		{
			HeroWaterController component = p.Hero.GetComponent<HeroWaterController>();
			if ((bool)component && s.RoomReady && !p.Hero.cState.transitioning)
			{
				component.ExitWaterRegion();
			}
		}
	}

	private readonly LocalSession s;

	private readonly SurfaceWaterBackend waterBackend;

	private readonly HashSet<SurfaceWaterRegion> disabling = new HashSet<SurfaceWaterRegion>(ReferenceComparer<SurfaceWaterRegion>.Instance);

	private readonly Dictionary<SurfaceWaterRegion, WaterRow> waters = new Dictionary<SurfaceWaterRegion, WaterRow>(ReferenceComparer<SurfaceWaterRegion>.Instance);

	private readonly Dictionary<ConveyorZone, ConveyorRow> conveyors = new Dictionary<ConveyorZone, ConveyorRow>();

	private ulong sequence;

	private int clearing;

	private static readonly FieldAccess.InstanceField<SurfaceWaterRegion, Collider2D> WaterCollider = FieldAccess.Instance<SurfaceWaterRegion, Collider2D>("heroColliderInside");

	private static readonly FieldAccess.InstanceField<SurfaceWaterRegion, bool> WaterInside = FieldAccess.Instance<SurfaceWaterRegion, bool>("isHeroInside");

	private static readonly FieldAccess.StaticField<UniqueList<SurfaceWaterRegion>> NativeRegions = FieldAccess.Static<UniqueList<SurfaceWaterRegion>>(typeof(SurfaceWaterRegion), "INSIDE_REGIONS");

	private static readonly FieldAccess.InstanceField<ConveyorZone, bool> ConveyorActive = FieldAccess.Instance<ConveyorZone, bool>("activated");

	private static readonly FieldAccess.InstanceField<ConveyorZone, bool> ConveyorEntered = FieldAccess.Instance<ConveyorZone, bool>("hasEntered");

	private static readonly FieldAccess.InstanceField<ConveyorZone, HeroController> ConveyorHero = FieldAccess.Instance<ConveyorZone, HeroController>("hc");

	private static readonly Action<SurfaceWaterRegion, HeroController> EnterNative = (Action<SurfaceWaterRegion, HeroController>)Delegate.CreateDelegate(typeof(Action<SurfaceWaterRegion, HeroController>), typeof(SurfaceWaterRegion).GetMethod("DoTriggerEnter", BindingFlags.Instance | BindingFlags.NonPublic));

	private static readonly Action<SurfaceWaterRegion, HeroController> ExitNative = (Action<SurfaceWaterRegion, HeroController>)Delegate.CreateDelegate(typeof(Action<SurfaceWaterRegion, HeroController>), typeof(SurfaceWaterRegion).GetMethod("DoSplashHeroOut", BindingFlags.Instance | BindingFlags.NonPublic));

	private static readonly Func<SurfaceWaterRegion, HeroWaterController, HeroController, bool> ReentryNative = (Func<SurfaceWaterRegion, HeroWaterController, HeroController, bool>)Delegate.CreateDelegate(typeof(Func<SurfaceWaterRegion, HeroWaterController, HeroController, bool>), typeof(SurfaceWaterRegion).GetMethod("TryReentryInternal", BindingFlags.Instance | BindingFlags.NonPublic));

	internal SurfaceContacts(LocalSession s, SurfaceWaterBackend? waterBackend = null)
	{
		this.s = s;
		this.waterBackend = waterBackend ?? new NativeWaterBackend(s);
	}

	private WaterRow Row(SurfaceWaterRegion region)
	{
		if (waters.TryGetValue(region, out WaterRow value))
		{
			return value;
		}
		value = new WaterRow();
		value.Cells[0].Handle = s.Primary.Handle;
		value.Cells[0].Collider = WaterCollider.Get(region);
		value.Cells[0].Inside = WaterInside.Get(region);
		if ((object)value.Cells[0].Collider != null)
		{
			value.Cells[0].Contacts.Add(waterBackend.Id(value.Cells[0].Collider));
		}
		waters.Add(region, value);
		return value;
	}

	private WaterCell Cell(WaterRow row, PlayerSlot p)
	{
		WaterCell waterCell = row.Cells[p.Index];
		if (waterCell.Handle != p.Handle)
		{
			waterCell.Revision++;
			waterCell.Handle = p.Handle;
			waterCell.Collider = null;
			waterCell.Inside = false;
			waterCell.Contacts.Clear();
		}
		return waterCell;
	}

	private static void Capture(SurfaceWaterRegion region, WaterCell cell)
	{
		cell.Collider = WaterCollider.Get(region);
		cell.Inside = WaterInside.Get(region);
	}

	private static void Apply(SurfaceWaterRegion region, WaterCell cell)
	{
		WaterCollider.Set(region, cell.Collider);
		WaterInside.Set(region, cell.Inside);
	}

	private WaterLease Enter(SurfaceWaterRegion region, WaterRow row, PlayerSlot p)
	{
		int current = row.Current;
		Capture(region, row.Cells[(current >= 0) ? current : 0]);
		WaterCell waterCell = Cell(row, p);
		row.Current = p.Index;
		Apply(region, waterCell);
		return new WaterLease(this, region, row, current, p.Index, waterCell.Handle, waterCell.Revision);
	}

	private static bool Inside(SurfaceWaterRegion region, WaterRow row, int index)
	{
		if (row.Current != index && (row.Current >= 0 || index != 0))
		{
			return row.Cells[index].Inside;
		}
		return WaterInside.Get(region);
	}

	private void Mirror(SurfaceWaterRegion region, WaterRow row)
	{
		bool inside = false;
		for (int i = 0; i < 8; i++)
		{
			if (Inside(region, row, i) && s.Registry.IsCurrent(row.Cells[i].Handle))
			{
				inside = true;
				break;
			}
		}
		waterBackend.Membership(region, inside);
	}

	internal bool WaterContact(SurfaceWaterRegion region, Collider2D collider, bool exit)
	{
		PlayerSlot playerSlot = s.Resolve(collider);
		if (playerSlot == null)
		{
			return !s.RetiredSource(collider ? collider.gameObject : null);
		}
		if (collider.gameObject.layer != 9)
		{
			return true;
		}
		if ((object)collider.gameObject != playerSlot.Hero.gameObject)
		{
			return false;
		}
		bool flag = playerSlot.Ready && !playerSlot.Down && !playerSlot.Suspended && !s.Rescue.IsGhost(playerSlot) && playerSlot.Hero.isHeroInPosition && !playerSlot.Hero.cState.hazardDeath && !playerSlot.Hero.cState.hazardRespawning;
		if (!exit & flag)
		{
			using (s.Context.Enter(playerSlot))
			{
				if (playerSlot.Data.isInvincible)
				{
					return false;
				}
				if (playerSlot.Hero.cState.isBinding && !Gameplay.SpellCrest.IsEquipped)
				{
					playerSlot.Hero.Body.linearVelocity = new Vector2(playerSlot.Hero.Body.linearVelocity.x, 0f);
					playerSlot.Hero.transform.Translate(Vector3.up * 0.2f, Space.World);
					return false;
				}
			}
		}
		return Contact(region, playerSlot, collider, waterBackend.Id(collider), exit, flag);
	}

	internal bool Contact(SurfaceWaterRegion region, PlayerSlot p, Collider2D collider, int id, bool exit, bool enterAllowed = true)
	{
		if (clearing > 0 || !s.IsCurrent(p) || disabling.Contains(region) || !waterBackend.Alive(region))
		{
			return false;
		}
		if (!exit && !enterAllowed)
		{
			return false;
		}
		if (exit && !waters.ContainsKey(region))
		{
			if (p.Index != 0)
			{
				return false;
			}
			Row(region);
		}
		WaterRow row = Row(region);
		WaterCell waterCell = Cell(row, p);
		using (s.Context.Enter(p))
		{
			using (Enter(region, row, p))
			{
				if (exit)
				{
					if (!waterCell.Contacts.Remove(id) || waterCell.Contacts.Count != 0)
					{
						return false;
					}
					WaterCollider.Set(region, null);
					if (WaterInside.Get(region))
					{
						waterBackend.Exit(region, p.Hero);
					}
					return false;
				}
				bool flag = waterCell.Contacts.Count == 0;
				if (!waterCell.Contacts.Add(id) || !flag)
				{
					return false;
				}
				WaterCollider.Set(region, collider);
				waterBackend.Enter(region, p.Hero);
				return false;
			}
		}
	}

	internal bool Reentry(HeroWaterController controller, HeroController hero)
	{
		PlayerSlot playerSlot = s.Resolve(hero);
		if (playerSlot == null)
		{
			return !s.RetiredSource(hero ? hero.gameObject : null);
		}
		Reenter(playerSlot, controller);
		return false;
	}

	internal void Reenter(PlayerSlot p, HeroWaterController controller)
	{
		if (clearing > 0 || !s.IsCurrent(p) || !p.Requested || !p.Ready || p.Down || p.Suspended)
		{
			return;
		}
		ActorHandle handle = p.Handle;
		using (s.Context.Enter(p))
		{
			if (p.Index == 0)
			{
				SurfaceWaterRegion[] array = waterBackend.NativeRegions().ToArray();
				foreach (SurfaceWaterRegion surfaceWaterRegion in array)
				{
					if (waterBackend.Alive(surfaceWaterRegion) && !waters.ContainsKey(surfaceWaterRegion) && !disabling.Contains(surfaceWaterRegion))
					{
						Row(surfaceWaterRegion);
					}
				}
			}
			KeyValuePair<SurfaceWaterRegion, WaterRow>[] array2 = waters.ToArray();
			for (int i = 0; i < array2.Length; i++)
			{
				KeyValuePair<SurfaceWaterRegion, WaterRow> keyValuePair = array2[i];
				if (handle != p.Handle || !s.IsCurrent(p))
				{
					break;
				}
				if (!waters.TryGetValue(keyValuePair.Key, out WaterRow value) || value != keyValuePair.Value || !waterBackend.Alive(keyValuePair.Key))
				{
					continue;
				}
				WaterCell waterCell = Cell(value, p);
				if (!Inside(keyValuePair.Key, value, p.Index) || waterCell.Contacts.Count == 0)
				{
					continue;
				}
				using (Enter(keyValuePair.Key, value, p))
				{
					if (waterBackend.Reenter(keyValuePair.Key, controller, p.Hero))
					{
						break;
					}
				}
			}
		}
	}

	internal int InsideCount(PlayerSlot p)
	{
		int num = 0;
		if (p.Index == 0)
		{
			foreach (SurfaceWaterRegion item in waterBackend.NativeRegions())
			{
				if (waterBackend.Alive(item) && !waters.ContainsKey(item))
				{
					num++;
				}
			}
		}
		foreach (KeyValuePair<SurfaceWaterRegion, WaterRow> item2 in waters)
		{
			WaterCell waterCell = item2.Value.Cells[p.Index];
			if (waterCell.Handle == p.Handle && s.Registry.IsCurrent(waterCell.Handle) && Inside(item2.Key, item2.Value, p.Index))
			{
				num++;
			}
		}
		return num;
	}

	internal void DisableWater(SurfaceWaterRegion region)
	{
		if (!waters.TryGetValue(region, out WaterRow row) || !disabling.Add(region))
		{
			return;
		}
		(ActorHandle, bool)[] array = row.Cells.Select((WaterCell c, int i) => (Handle: c.Handle, Inside: Inside(region, row, i))).ToArray();
		waters.Remove(region);
		List<Exception> list = null;
		try
		{
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				if (!array[playerSlot.Index].Item2 || !(array[playerSlot.Index].Item1 == playerSlot.Handle) || !s.IsCurrent(playerSlot))
				{
					continue;
				}
				try
				{
					using (s.Context.Enter(playerSlot))
					{
						waterBackend.Disable(playerSlot);
					}
				}
				catch (Exception item)
				{
					(list ?? (list = new List<Exception>())).Add(item);
				}
			}
		}
		finally
		{
			WaterCell[] cells = row.Cells;
			foreach (WaterCell obj in cells)
			{
				obj.Revision++;
				obj.Inside = false;
				obj.Collider = null;
				obj.Contacts.Clear();
			}
			waterBackend.Membership(region, inside: false);
			WaterInside.Set(region, value: false);
			WaterCollider.Set(region, null);
			disabling.Remove(region);
		}
		if (list == null)
		{
			return;
		}
		throw new AggregateException("Water region cleanup", list);
	}

	private ConveyorRow Conveyor(ConveyorZone zone)
	{
		if (conveyors.TryGetValue(zone, out ConveyorRow value))
		{
			return value;
		}
		value = new ConveyorRow(s.Registry);
		conveyors.Add(zone, value);
		if (ConveyorEntered.Get(zone) && ConveyorHero.Get(zone) == s.Primary.Hero)
		{
			Collider2D component = s.Primary.Hero.GetComponent<Collider2D>();
			if ((bool)component)
			{
				value.Contacts.Enter(s.Primary.Handle, component.GetInstanceID());
				value.Order[0] = ++sequence;
			}
		}
		return value;
	}

	internal bool ConveyorContact(ConveyorZone zone, Collider2D collider, bool exit)
	{
		PlayerSlot playerSlot = s.Resolve(collider);
		if (playerSlot == null || collider.gameObject.layer != 9)
		{
			return true;
		}
		if (!exit && (!ConveyorActive.Get(zone) || !playerSlot.Ready || playerSlot.Down || playerSlot.Suspended || s.Rescue.IsGhost(playerSlot)))
		{
			return false;
		}
		ConveyorRow conveyorRow = Conveyor(zone);
		if (exit)
		{
			conveyorRow.Contacts.Exit(playerSlot.Handle, collider.GetInstanceID());
		}
		else
		{
			bool flag = !conveyorRow.Contacts.Contains(playerSlot.Handle);
			conveyorRow.Contacts.Enter(playerSlot.Handle, collider.GetInstanceID());
			if (flag)
			{
				conveyorRow.Order[playerSlot.Index] = ++sequence;
			}
		}
		ApplyConveyor(playerSlot);
		return false;
	}

	private void ApplyConveyor(PlayerSlot p)
	{
		if (!s.IsCurrent(p) || !p.Hero)
		{
			return;
		}
		ConveyorZone conveyorZone = null;
		ulong num = 0uL;
		foreach (KeyValuePair<ConveyorZone, ConveyorRow> conveyor in conveyors)
		{
			if ((bool)conveyor.Key && conveyor.Value.Contacts.Contains(p.Handle) && conveyor.Value.Order[p.Index] >= num)
			{
				conveyorZone = conveyor.Key;
				num = conveyor.Value.Order[p.Index];
			}
		}
		using (s.Context.Enter(p))
		{
			ConveyorMovementHero component = p.Hero.GetComponent<ConveyorMovementHero>();
			if ((bool)component)
			{
				component.StopConveyorMove();
			}
			p.Hero.cState.inConveyorZone = false;
			p.Hero.cState.onConveyorV = false;
			if (!conveyorZone)
			{
				return;
			}
			if (conveyorZone.vertical)
			{
				if ((bool)component)
				{
					component.StartConveyorMove(0f, conveyorZone.speed);
				}
				p.Hero.cState.onConveyorV = true;
			}
			else
			{
				p.Hero.SetConveyorSpeed(conveyorZone.speed);
				p.Hero.cState.inConveyorZone = true;
			}
		}
	}

	internal void DisableConveyor(ConveyorZone zone)
	{
		if (!conveyors.Remove(zone))
		{
			return;
		}
		ConveyorEntered.Set(zone, value: false);
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Ready)
			{
				ApplyConveyor(playerSlot);
			}
		}
	}

	internal void ConveyorSpeedChanged(ConveyorZone zone)
	{
		if (!conveyors.TryGetValue(zone, out ConveyorRow value))
		{
			return;
		}
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Ready && value.Contacts.Contains(playerSlot.Handle))
			{
				ApplyConveyor(playerSlot);
			}
		}
	}

	internal void Retire(PlayerSlot p)
	{
		foreach (ConveyorRow value in conveyors.Values)
		{
			value.Contacts.Retire(p.Handle);
		}
		foreach (KeyValuePair<SurfaceWaterRegion, WaterRow> item in waters)
		{
			WaterCell waterCell = item.Value.Cells[p.Index];
			if (waterCell.Handle != p.Handle)
			{
				continue;
			}
			waterCell.Revision++;
			waterCell.Contacts.Clear();
			waterCell.Inside = false;
			waterCell.Collider = null;
			if (waterBackend.Alive(item.Key))
			{
				if (item.Value.Current == p.Index || (p.Index == 0 && item.Value.Current < 0))
				{
					Apply(item.Key, waterCell);
				}
				Mirror(item.Key, item.Value);
			}
		}
	}

	internal void Clear()
	{
		clearing++;
		List<Exception> list = null;
		try
		{
			KeyValuePair<SurfaceWaterRegion, WaterRow>[] array = waters.ToArray();
			for (int i = 0; i < array.Length; i++)
			{
				KeyValuePair<SurfaceWaterRegion, WaterRow> keyValuePair = array[i];
				try
				{
					if (waterBackend.Alive(keyValuePair.Key))
					{
						DisableWater(keyValuePair.Key);
					}
				}
				catch (Exception item)
				{
					(list ?? (list = new List<Exception>())).Add(item);
				}
			}
			KeyValuePair<ConveyorZone, ConveyorRow>[] array2 = conveyors.ToArray();
			for (int i = 0; i < array2.Length; i++)
			{
				KeyValuePair<ConveyorZone, ConveyorRow> keyValuePair2 = array2[i];
				try
				{
					if ((bool)keyValuePair2.Key)
					{
						DisableConveyor(keyValuePair2.Key);
					}
				}
				catch (Exception item2)
				{
					(list ?? (list = new List<Exception>())).Add(item2);
				}
			}
		}
		finally
		{
			waters.Clear();
			conveyors.Clear();
			clearing--;
		}
		if (list != null)
		{
			throw new AggregateException("Surface contact cleanup", list);
		}
	}
}
