using System;
using System.Collections.Generic;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal sealed class PartyDeliveries
{
	private sealed class Entry
	{
		internal DeliveryQuestItem.ActiveItem Item;

		internal PlayerSlot Owner;

		internal Guid Identity;

		internal long Seen;

		internal int Amount;

		internal float Duration;

		internal float Remaining;

		internal PlayerSlot? EffectOwner;

		internal ActorHandle EffectHandle;

		internal bool Hitting;
	}

	private sealed class NativeBackend : DeliveryBackend
	{
		private static readonly Func<int> QuestVersion = FieldAccess.StaticMethod<Func<int>>(typeof(QuestManager), "get_Version", Array.Empty<Type>());

		private static readonly Func<int> ItemVersion = FieldAccess.StaticMethod<Func<int>>(typeof(CollectableItemManager), "get_Version", Array.Empty<Type>());

		private static readonly Func<IEnumerable<DeliveryQuestItem.ActiveItem>> Read = FieldAccess.StaticMethod<Func<IEnumerable<DeliveryQuestItem.ActiveItem>>>(typeof(DeliveryQuestItem), "GetActiveItems", Array.Empty<Type>());

		private static readonly Func<DeliveryQuestItem, int, float> Chunk = FieldAccess.OpenMethod<Func<DeliveryQuestItem, int, float>>(typeof(DeliveryQuestItem), "GetChunkDuration", new Type[1] { typeof(int) });

		private static readonly Func<CollectableItem, int> Count = FieldAccess.OpenMethod<Func<CollectableItem, int>>(typeof(CollectableItem), "get_CollectedAmount", Array.Empty<Type>());

		private static readonly Action<DeliveryQuestItem.ActiveItem, bool, int> Damage = FieldAccess.StaticMethod<Action<DeliveryQuestItem.ActiveItem, bool, int>>(typeof(DeliveryQuestItem), "TakeHitForItem", new Type[3]
		{
			typeof(DeliveryQuestItem.ActiveItem),
			typeof(bool),
			typeof(int)
		});

		private static readonly Action<HeroController, DeliveryQuestItem> Spawn = FieldAccess.OpenMethod<Action<HeroController, DeliveryQuestItem>>(typeof(HeroController), "SpawnDeliveryItemEffect", new Type[1] { typeof(DeliveryQuestItem) });

		private static readonly Action<HeroController, DeliveryQuestItem> Remove = FieldAccess.OpenMethod<Action<HeroController, DeliveryQuestItem>>(typeof(HeroController), "RemoveDeliveryItemEffect", new Type[1] { typeof(DeliveryQuestItem) });

		private static readonly FieldAccess.InstanceField<HeroController, List<HeroController.DeliveryTimer>?> Native = FieldAccess.Instance<HeroController, List<HeroController.DeliveryTimer>>("currentTimedDeliveries");

		internal override long Version => ((long)QuestVersion() << 32) | (uint)ItemVersion();

		internal override IEnumerable<DeliveryQuestItem.ActiveItem> Items()
		{
			return Read();
		}

		internal override float Duration(DeliveryQuestItem.ActiveItem item)
		{
			return Chunk(item.Item, item.MaxCount);
		}

		internal override int Amount(DeliveryQuestItem item)
		{
			return Count(item);
		}

		internal override void Hit(DeliveryQuestItem.ActiveItem item, bool effect, int amount)
		{
			Damage(item, effect, amount);
		}

		internal override IEnumerable<HeroController.DeliveryTimer> NativeTimers(PlayerSlot p)
		{
			IEnumerable<HeroController.DeliveryTimer> enumerable = Native.Get(p.Hero);
			return enumerable ?? Array.Empty<HeroController.DeliveryTimer>();
		}

		internal override void AdoptTimers(PlayerSlot p, List<HeroController.DeliveryTimer> timers)
		{
			Native.Set(p.Hero, timers);
			foreach (HeroController.DeliveryTimer timer in timers)
			{
				Spawn(p.Hero, timer.Item.Item);
			}
		}

		internal override void Effect(PlayerSlot p, DeliveryQuestItem item, bool spawn)
		{
			if (spawn)
			{
				Spawn(p.Hero, item);
			}
			else
			{
				Remove(p.Hero, item);
			}
		}
	}

	private readonly LocalSession s;

	private readonly DeliveryBackend backend;

	private readonly Dictionary<DeliveryQuestItem, Entry> entries = new Dictionary<DeliveryQuestItem, Entry>(ReferenceComparer<DeliveryQuestItem>.Instance);

	private readonly List<Entry> active = new List<Entry>();

	private readonly List<Entry> removed = new List<Entry>();

	private readonly List<Entry> due = new List<Entry>();

	private readonly List<HeroController.DeliveryTimer> timers = new List<HeroController.DeliveryTimer>();

	private bool enabled;

	private bool refreshing;

	private bool effectsSync;

	private bool clearing;

	private bool dirty = true;

	private int callbacks;

	private int lifecycle;

	private long version = long.MinValue;

	private long serial;

	private int lastFrame = int.MinValue;

	internal string LastError = "";

	internal bool Enabled
	{
		get
		{
			if (clearing)
			{
				return false;
			}
			if (enabled)
			{
				return true;
			}
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				if (playerSlot.Index > 0 && playerSlot.Requested)
				{
					Activate();
					return true;
				}
			}
			return false;
		}
	}

	internal IEnumerable<HeroController.DeliveryTimer> Timers
	{
		get
		{
			Refresh();
			BuildTimers();
			return timers;
		}
	}

	internal PartyDeliveries(LocalSession session)
		: this(session, new NativeBackend())
	{
	}

	internal PartyDeliveries(LocalSession session, DeliveryBackend backend)
	{
		s = session;
		this.backend = backend;
	}

	private void Activate()
	{
		enabled = true;
		lifecycle++;
		Refresh();
		foreach (HeroController.DeliveryTimer item in backend.NativeTimers(s.Primary))
		{
			if ((object)item.Item.Item != null && entries.TryGetValue(item.Item.Item, out Entry value) && Valid(item.TimeLeft) && item.TimeLeft <= value.Duration)
			{
				value.Remaining = item.TimeLeft;
			}
		}
		BuildTimers();
	}

	private static bool Valid(float value)
	{
		if (value >= 0f && !float.IsNaN(value))
		{
			return !float.IsInfinity(value);
		}
		return false;
	}

	private PlayerSlot Carrier(Entry e)
	{
		if (!e.Owner.Requested || !(e.Owner.Identity == e.Identity))
		{
			return s.Primary;
		}
		return e.Owner;
	}

	private bool Current(Entry e)
	{
		if (e.Seen == serial && entries.TryGetValue(e.Item.Item, out Entry value) && e == value)
		{
			return e.Amount > 0;
		}
		return false;
	}

	internal void Collected(DeliveryQuestItem item, PlayerSlot player)
	{
		if (Enabled)
		{
			Refresh();
			if (!entries.TryGetValue(item, out Entry value))
			{
				Dictionary<DeliveryQuestItem, Entry> dictionary = entries;
				Entry entry = new Entry
				{
					Item = new DeliveryQuestItem.ActiveItem
					{
						Item = item
					}
				};
				value = entry;
				dictionary[item] = entry;
			}
			value.Owner = player;
			value.Identity = player.Identity;
			dirty = true;
			s.Trace?.Record("delivery", "package collected", player.Index + 1);
		}
	}

	internal void Taken(DeliveryQuestItem item)
	{
		if (enabled)
		{
			dirty = true;
			if (callbacks <= 0)
			{
				Refresh();
				SyncEffects();
				BuildTimers();
			}
		}
	}

	private void Refresh()
	{
		if (refreshing || callbacks > 0)
		{
			dirty = true;
			return;
		}
		long num = backend.Version;
		if (!dirty && version == num)
		{
			return;
		}
		refreshing = true;
		dirty = false;
		version = num;
		serial++;
		try
		{
			active.Clear();
			foreach (DeliveryQuestItem.ActiveItem item2 in backend.Items())
			{
				if ((object)item2.Item != null)
				{
					if (!entries.TryGetValue(item2.Item, out Entry value))
					{
						Dictionary<DeliveryQuestItem, Entry> dictionary = entries;
						DeliveryQuestItem item = item2.Item;
						Entry entry = new Entry
						{
							Owner = s.Primary,
							Identity = s.Primary.Identity
						};
						value = entry;
						dictionary[item] = entry;
					}
					int num2 = backend.Amount(item2.Item);
					float num3 = backend.Duration(item2);
					if (!Valid(num3))
					{
						num3 = 0f;
					}
					if (value.Duration != num3 || value.Amount != num2)
					{
						value.Remaining = num3;
					}
					value.Item = item2;
					value.Item.CurrentCount = num2;
					value.Duration = num3;
					value.Amount = num2;
					value.Seen = serial;
					PlayerSlot playerSlot = Carrier(value);
					if (playerSlot != value.Owner)
					{
						value.Owner = playerSlot;
						value.Identity = playerSlot.Identity;
					}
					if (num2 > 0)
					{
						active.Add(value);
					}
				}
			}
			removed.Clear();
			foreach (Entry value2 in entries.Values)
			{
				if (value2.Seen != serial)
				{
					removed.Add(value2);
				}
			}
			foreach (Entry item3 in removed)
			{
				if (item3.Seen != 0L || item3.Owner == null)
				{
					entries.Remove(item3.Item.Item);
					RemoveEffect(item3);
				}
			}
		}
		catch
		{
			dirty = true;
			throw;
		}
		finally
		{
			refreshing = false;
		}
	}

	private void RemoveEffect(Entry e)
	{
		PlayerSlot effectOwner = e.EffectOwner;
		ActorHandle effectHandle = e.EffectHandle;
		e.EffectOwner = null;
		e.EffectHandle = default;
		if (effectOwner == null || effectOwner.Handle != effectHandle || !s.IsCurrent(effectOwner))
		{
			return;
		}
		try
		{
			using (s.Context.Enter(effectOwner))
			{
				callbacks++;
				try
				{
					backend.Effect(effectOwner, e.Item.Item, spawn: false);
				}
				finally
				{
					callbacks--;
				}
			}
		}
		catch (Exception ex)
		{
			LastError = ex.GetBaseException().Message;
		}
	}

	private void SyncEffects()
	{
		if (effectsSync || callbacks > 0)
		{
			return;
		}
		effectsSync = true;
		int num = lifecycle;
		try
		{
			foreach (Entry item in active)
			{
				PlayerSlot playerSlot = Carrier(item);
				if (item.Duration <= 0f || !playerSlot.Ready || playerSlot.Initializing || playerSlot.Down || playerSlot.Suspended || playerSlot.WaitingForExit || !playerSlot.Connected || playerSlot.Data.health <= 0 || !s.IsCurrent(playerSlot))
				{
					RemoveEffect(item);
				}
				else
				{
					if (item.EffectOwner == playerSlot && item.EffectHandle == playerSlot.Handle)
					{
						continue;
					}
					RemoveEffect(item);
					ActorHandle handle = playerSlot.Handle;
					try
					{
						using (s.Context.Enter(playerSlot))
						{
							callbacks++;
							try
							{
								backend.Effect(playerSlot, item.Item.Item, spawn: true);
							}
							finally
							{
								callbacks--;
							}
							item.EffectOwner = playerSlot;
							item.EffectHandle = handle;
							if (Carrier(item) != playerSlot || playerSlot.Handle != handle)
							{
								RemoveEffect(item);
							}
						}
					}
					catch (Exception ex)
					{
						LastError = ex.GetBaseException().Message;
					}
					if (num != lifecycle || !enabled)
					{
						break;
					}
				}
			}
		}
		finally
		{
			effectsSync = false;
		}
	}

	internal void Setup(PlayerSlot? player)
	{
		if (Enabled)
		{
			dirty = true;
			Refresh();
			SyncEffects();
			BuildTimers();
		}
	}

	private void BuildTimers()
	{
		timers.Clear();
		foreach (Entry item in active)
		{
			if (item.Duration > 0f && Current(item))
			{
				timers.Add(new HeroController.DeliveryTimer
				{
					Item = item.Item,
					TimeLeft = item.Remaining
				});
			}
		}
	}

	internal void Tick(float delta, int frame, bool advancing)
	{
		try
		{
			if (!Enabled)
			{
				return;
			}
			int num = lifecycle;
			Refresh();
			SyncEffects();
			if (num != lifecycle || !enabled || lastFrame == frame)
			{
				return;
			}
			lastFrame = frame;
			if (!advancing || !Valid(delta) || delta <= 0f)
			{
				BuildTimers();
				return;
			}
			due.Clear();
			foreach (Entry item in active)
			{
				if (item.Duration > 0f)
				{
					item.Remaining = Math.Max(0f, item.Remaining - delta);
					if (item.Remaining <= 0f)
					{
						due.Add(item);
					}
				}
			}
			Entry[] array = due.ToArray();
			foreach (Entry entry in array)
			{
				if (Current(entry))
				{
					entry.Remaining = entry.Duration;
					DeliverHit(entry, effects: false, 1);
					if (num != lifecycle || !enabled)
					{
						return;
					}
				}
			}
			BuildTimers();
		}
		catch (Exception ex)
		{
			LastError = ex.ToString();
		}
	}

	private void DeliverHit(Entry e, bool effects, int hits)
	{
		if (e.Hitting)
		{
			return;
		}
		PlayerSlot playerSlot = Carrier(e);
		if (!s.IsCurrent(playerSlot) || !playerSlot.Requested)
		{
			e.Remaining = 0f;
			return;
		}
		int num = backend.Amount(e.Item.Item);
		int num2 = lifecycle;
		e.Hitting = true;
		try
		{
			using (s.Context.Enter(playerSlot))
			{
				callbacks++;
				try
				{
					backend.Hit(e.Item, effects, hits);
				}
				finally
				{
					callbacks--;
				}
				if (!effects && backend.Amount(e.Item.Item) >= num)
				{
					e.Remaining = 0f;
				}
			}
		}
		catch (Exception ex)
		{
			LastError = ex.ToString();
			if (backend.Amount(e.Item.Item) >= num)
			{
				e.Remaining = 0f;
			}
		}
		finally
		{
			e.Hitting = false;
			if (enabled && num2 == lifecycle)
			{
				dirty = true;
				Refresh();
			}
		}
	}

	internal void Hit(PlayerSlot player, int hits)
	{
		if (hits <= 0 || !Enabled)
		{
			return;
		}
		Refresh();
		due.Clear();
		foreach (Entry item in active)
		{
			if (Carrier(item) == player)
			{
				due.Add(item);
			}
		}
		Entry[] array = due.ToArray();
		foreach (Entry e in array)
		{
			if (Current(e))
			{
				DeliverHit(e, effects: true, hits);
			}
		}
		SyncEffects();
		BuildTimers();
	}

	internal int CarrierOf(DeliveryQuestItem item)
	{
		if (!entries.TryGetValue(item, out Entry value))
		{
			return -1;
		}
		return Carrier(value).Index;
	}

	internal float Remaining(DeliveryQuestItem item)
	{
		if (!entries.TryGetValue(item, out Entry value))
		{
			return 0f;
		}
		return value.Remaining;
	}

	internal void Leaving(PlayerSlot player)
	{
		foreach (Entry item in new List<Entry>(entries.Values))
		{
			if (item.Owner == player)
			{
				item.Owner = s.Primary;
				item.Identity = s.Primary.Identity;
				RemoveEffect(item);
			}
		}
		dirty = true;
	}

	internal void RetireBody(PlayerSlot player)
	{
		foreach (Entry item in new List<Entry>(entries.Values))
		{
			if (item.EffectOwner == player)
			{
				RemoveEffect(item);
			}
		}
	}

	internal void Clear()
	{
		if (clearing)
		{
			return;
		}
		clearing = true;
		bool flag = enabled;
		try
		{
			if (!flag)
			{
				return;
			}
			if (!refreshing && callbacks == 0)
			{
				Refresh();
			}
			enabled = false;
			lifecycle++;
			Entry[] array = active.ToArray();
			foreach (Entry entry in array)
			{
				entry.Owner = s.Primary;
				entry.Identity = s.Primary.Identity;
				RemoveEffect(entry);
			}
			BuildTimers();
			if (s.IsCurrent(s.Primary))
			{
				using (s.Context.Enter(s.Primary))
				{
					backend.AdoptTimers(s.Primary, new List<HeroController.DeliveryTimer>(timers));
					return;
				}
			}
		}
		finally
		{
			enabled = false;
			entries.Clear();
			active.Clear();
			removed.Clear();
			due.Clear();
			timers.Clear();
			dirty = true;
			version = long.MinValue;
			lastFrame = int.MinValue;
			clearing = false;
		}
	}

	internal object Snapshot()
	{
		return new
		{
			enabled = enabled,
			packages = active.Count,
			error = LastError
		};
	}
}
