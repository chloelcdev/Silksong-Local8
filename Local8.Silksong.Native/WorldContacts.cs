using System.Collections.Generic;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class WorldContacts
{
	private readonly LocalSession s;

	private readonly Dictionary<WalkArea, ContactOccupancy> walks = new Dictionary<WalkArea, ContactOccupancy>();

	private readonly Dictionary<HazardRespawnTrigger, HashSet<ActorHandle>> hazards = new Dictionary<HazardRespawnTrigger, HashSet<ActorHandle>>();

	private readonly Dictionary<WaterfallRegion, ContactOccupancy> falls = new Dictionary<WaterfallRegion, ContactOccupancy>();

	private readonly Dictionary<WaterfallRegion, double[]> nextFling = new Dictionary<WaterfallRegion, double[]>();

	private static readonly FieldAccess.InstanceField<WalkArea, bool> Activated = FieldAccess.Instance<WalkArea, bool>("activated");

	private static readonly FieldAccess.InstanceField<HazardRespawnTrigger, bool> Inactive = FieldAccess.Instance<HazardRespawnTrigger, bool>("inactive");

	private static readonly FieldAccess.InstanceField<WaterfallRegion, float> Down = FieldAccess.Instance<WaterfallRegion, float>("downVelocity");

	private static readonly FieldAccess.InstanceField<WaterfallRegion, float> Delay = FieldAccess.Instance<WaterfallRegion, float>("heroDropletFlingDelay");

	private static readonly FieldAccess.InstanceField<WaterfallRegion, FlingUtils.Config> Fling = FieldAccess.Instance<WaterfallRegion, FlingUtils.Config>("heroDropletFling");

	private static readonly FieldAccess.InstanceField<WaterfallRegion, Vector3> Offset = FieldAccess.Instance<WaterfallRegion, Vector3>("heroDropletFlingOffset");

	internal WorldContacts(LocalSession s)
	{
		this.s = s;
	}

	internal bool Walk(WalkArea area, Collider2D collider, bool exit)
	{
		PlayerSlot playerSlot = s.Resolve(collider);
		if (playerSlot == null || collider.gameObject.layer != 9)
		{
			return true;
		}
		if (!walks.TryGetValue(area, out ContactOccupancy value))
		{
			value = (walks[area] = new ContactOccupancy(s.Registry));
		}
		if (exit)
		{
			value.Exit(playerSlot.Handle, collider.GetInstanceID());
		}
		else
		{
			value.Enter(playerSlot.Handle, collider.GetInstanceID());
		}
		ApplyWalk(playerSlot);
		return false;
	}

	private void ApplyWalk(PlayerSlot p)
	{
		if (!s.IsCurrent(p) || !p.Hero)
		{
			return;
		}
		bool walkZone = false;
		foreach (KeyValuePair<WalkArea, ContactOccupancy> walk in walks)
		{
			if ((bool)walk.Key && walk.Value.Contains(p.Handle))
			{
				walkZone = true;
				break;
			}
		}
		using (s.Context.Enter(p))
		{
			p.Hero.SetWalkZone(walkZone);
		}
	}

	internal void DisableWalk(WalkArea area)
	{
		if (!walks.Remove(area))
		{
			return;
		}
		Activated.Set(area, value: false);
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Ready)
			{
				ApplyWalk(playerSlot);
			}
		}
	}

	internal bool Hazard(HazardRespawnTrigger trigger, Collider2D collider)
	{
		PlayerSlot playerSlot = s.Resolve(collider);
		if (playerSlot == null || collider.gameObject.layer != 9)
		{
			return true;
		}
		if (HazardRespawnTrigger.IsSuppressed || !trigger.respawnMarker || playerSlot.Down || playerSlot.Suspended || s.Rescue.IsGhost(playerSlot))
		{
			return false;
		}
		if (!hazards.TryGetValue(trigger, out HashSet<ActorHandle> value))
		{
			value = (hazards[trigger] = new HashSet<ActorHandle>());
			if (Inactive.Get(trigger))
			{
				value.Add(s.Primary.Handle);
			}
		}
		if (trigger.fireOnce && value.Contains(playerSlot.Handle))
		{
			return false;
		}
		using (s.Context.Enter(playerSlot))
		{
			playerSlot.Data.SetHazardRespawn(trigger.respawnMarker);
			value.Add(playerSlot.Handle);
			if (playerSlot.Index == 0 && trigger.fireOnce)
			{
				Inactive.Set(trigger, value: true);
			}
			return false;
		}
	}

	internal bool Waterfall(WaterfallRegion region, Collider2D collider, bool exit)
	{
		PlayerSlot playerSlot = s.Resolve(collider);
		if (playerSlot == null || collider.gameObject.layer != 9)
		{
			return true;
		}
		if (!falls.TryGetValue(region, out ContactOccupancy value))
		{
			value = (falls[region] = new ContactOccupancy(s.Registry));
			nextFling[region] = new double[8];
		}
		bool flag = value.Contains(playerSlot.Handle);
		if (exit)
		{
			value.Exit(playerSlot.Handle, collider.GetInstanceID());
		}
		else
		{
			value.Enter(playerSlot.Handle, collider.GetInstanceID());
		}
		if (playerSlot.Index == 0)
		{
			return true;
		}
		if (!exit && !flag && !playerSlot.Hero.controlReqlinquished)
		{
			using (s.Context.Enter(playerSlot))
			{
				playerSlot.Hero.RecoilDown();
			}
		}
		return false;
	}

	internal bool WaterfallTick(WaterfallRegion region)
	{
		if (!falls.TryGetValue(region, out ContactOccupancy value))
		{
			return true;
		}
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (!playerSlot.Alive || playerSlot.Suspended || s.Rescue.IsGhost(playerSlot) || !value.Contains(playerSlot.Handle))
			{
				continue;
			}
			using (s.Context.Enter(playerSlot))
			{
				if (!playerSlot.Hero.cState.swimming && !playerSlot.Hero.cState.onGround)
				{
					Vector2 linearVelocity = playerSlot.Hero.Body.linearVelocity;
					linearVelocity.y = Mathf.Max(linearVelocity.y - Down.Get(region) * Time.fixedDeltaTime, 0f - playerSlot.Hero.GetMaxFallVelocity());
					playerSlot.Hero.Body.linearVelocity = linearVelocity;
				}
				if (Time.timeAsDouble >= nextFling[region][playerSlot.Index])
				{
					nextFling[region][playerSlot.Index] = Time.timeAsDouble + (double)Delay.Get(region);
					FlingUtils.SpawnAndFling(Fling.Get(region), playerSlot.Hero.transform, Offset.Get(region));
				}
			}
		}
		return false;
	}

	internal void Retire(PlayerSlot p)
	{
		foreach (ContactOccupancy value in walks.Values)
		{
			value.Retire(p.Handle);
		}
		foreach (ContactOccupancy value2 in falls.Values)
		{
			value2.Retire(p.Handle);
		}
		foreach (HashSet<ActorHandle> value3 in hazards.Values)
		{
			value3.Remove(p.Handle);
		}
	}

	internal void Clear()
	{
		foreach (KeyValuePair<WalkArea, ContactOccupancy> walk in walks)
		{
			if ((bool)walk.Key)
			{
				Activated.Set(walk.Key, value: false);
			}
		}
		walks.Clear();
		falls.Clear();
		nextFling.Clear();
		hazards.Clear();
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Ready && (bool)playerSlot.Hero)
			{
				using (s.Context.Enter(playerSlot))
				{
					playerSlot.Hero.SetWalkZone(inWalkZone: false);
				}
			}
		}
	}
}
