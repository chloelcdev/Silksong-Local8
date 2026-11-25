using System;
using System.Collections.Generic;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyInteractions
{
	private readonly LocalSession s;

	private readonly Dictionary<InteractableBase, ContactOccupancy> contacts = new Dictionary<InteractableBase, ContactOccupancy>(ReferenceComparer<InteractableBase>.Instance);

	private readonly Dictionary<CollectableItemPickup, PresenceEdges> pickups = new Dictionary<CollectableItemPickup, PresenceEdges>(ReferenceComparer<CollectableItemPickup>.Instance);

	private readonly ActorHandle[] present = new ActorHandle[8];

	private static readonly FieldAccess.InstanceField<CollectableItemPickup, TrackTriggerObjects?> PickupSensor = FieldAccess.Instance<CollectableItemPickup, TrackTriggerObjects>("pickupTrigger");

	private static readonly FieldAccess.InstanceField<CollectableItemPickup, bool> WasInside = FieldAccess.Instance<CollectableItemPickup, bool>("wasInsidePickupTrigger");

	private static readonly FieldAccess.InstanceField<CollectableItemPickup, bool> Collected = FieldAccess.Instance<CollectableItemPickup, bool>("activatedRead");

	private static readonly FieldAccess.InstanceField<InteractableBase, bool> Queueing = FieldAccess.Instance<InteractableBase, bool>("isQueueing");

	internal PartyInteractions(LocalSession session)
	{
		s = session;
	}

	internal bool Contact(InteractableBase source, Collider2D col, bool enter, bool local)
	{
		PlayerSlot playerSlot = s.Resolve(col);
		if (playerSlot == null)
		{
			return !s.RetiredSource(col ? col.gameObject : null);
		}
		if (!local || !source.EnterDetector)
		{
			if (!contacts.TryGetValue(source, out ContactOccupancy value))
			{
				value = (contacts[source] = new ContactOccupancy(s.Registry));
			}
			if (enter)
			{
				value.Enter(playerSlot.Handle, col.GetInstanceID());
			}
			else
			{
				value.Exit(playerSlot.Handle, col.GetInstanceID());
			}
		}
		return playerSlot.Index == 0;
	}

	internal bool Contains(InteractableBase source, PlayerSlot p)
	{
		if (contacts.TryGetValue(source, out ContactOccupancy value))
		{
			return value.Contains(p.Handle);
		}
		return false;
	}

	internal PlayerSlot? PickupOwner(CollectableItemPickup pickup)
	{
		TrackTriggerObjects trackTriggerObjects = PickupSensor.Get(pickup);
		if (!trackTriggerObjects)
		{
			return null;
		}
		PlayerSlot playerSlot = null;
		float num = float.PositiveInfinity;
		foreach (GameObject insideGameObject in trackTriggerObjects.InsideGameObjects)
		{
			PlayerSlot playerSlot2 = s.Resolve(insideGameObject);
			if (playerSlot2 == null || !playerSlot2.Alive || !playerSlot2.Connected || playerSlot2.Suspended || playerSlot2.WaitingForExit || s.Rescue.IsGhost(playerSlot2))
			{
				continue;
			}
			float sqrMagnitude = (playerSlot2.Hero.transform.position - pickup.transform.position).sqrMagnitude;
			if (sqrMagnitude > num || (sqrMagnitude == num && playerSlot != null && playerSlot2.Index >= playerSlot.Index))
			{
				continue;
			}
			using (s.Context.Enter(playerSlot2))
			{
				if (!pickup.Item || pickup.Item.CanGetMore())
				{
					playerSlot = playerSlot2;
					num = sqrMagnitude;
				}
			}
		}
		return playerSlot;
	}

	internal void UpdatePickup(CollectableItemPickup pickup)
	{
		if (Collected.Get(pickup))
		{
			pickups.Remove(pickup);
			return;
		}
		TrackTriggerObjects trackTriggerObjects = PickupSensor.Get(pickup);
		if (!trackTriggerObjects)
		{
			return;
		}
		if (!pickups.TryGetValue(pickup, out PresenceEdges value))
		{
			value = (pickups[pickup] = new PresenceEdges(s.Registry));
		}
		Array.Clear(present, 0, 8);
		foreach (GameObject insideGameObject in trackTriggerObjects.InsideGameObjects)
		{
			PlayerSlot playerSlot = s.Resolve(insideGameObject);
			if (playerSlot != null && playerSlot.Alive && playerSlot.Connected && !playerSlot.Suspended && !playerSlot.WaitingForExit && !s.Rescue.IsGhost(playerSlot))
			{
				present[playerSlot.Index] = playerSlot.Handle;
			}
		}
		if (value.Update(present) != 0)
		{
			WasInside.Set(pickup, value: false);
		}
	}

	internal void DisablePickup(CollectableItemPickup pickup)
	{
		pickups.Remove(pickup);
	}

	internal InteractableBase? Select(PlayerSlot p)
	{
		if (contacts.Count == 0)
		{
			return null;
		}
		Vector3 position = p.Hero.transform.position;
		InteractableBase result = null;
		float num = float.PositiveInfinity;
		int num2 = -1;
		foreach (KeyValuePair<InteractableBase, ContactOccupancy> contact in contacts)
		{
			InteractableBase key = contact.Key;
			if (contact.Value.Contains(p.Handle) && (bool)key && key.isActiveAndEnabled && (!key.IsDisabled || Queueing.Get(key)) && !key.IsBlocked)
			{
				float sqrMagnitude = ((key.PromptMarker ? key.PromptMarker : key.transform).position - position).sqrMagnitude;
				int num3 = PartyInteractionRouting.Rank(key.Priority);
				if (PartyMath.Finite(sqrMagnitude) && !(sqrMagnitude < 0f) && (num3 > num2 || (num3 == num2 && sqrMagnitude < num)))
				{
					result = key;
					num = sqrMagnitude;
					num2 = num3;
				}
			}
		}
		return result;
	}

	internal TransitionPoint? Door(PlayerSlot p)
	{
		TransitionPoint result = null;
		float num = float.PositiveInfinity;
		foreach (KeyValuePair<InteractableBase, ContactOccupancy> contact in contacts)
		{
			if (contact.Key is TransitionPoint transitionPoint && (bool)transitionPoint && transitionPoint.isADoor && !transitionPoint.isInactive && !transitionPoint.IsDisabled && !transitionPoint.IsBlocked && contact.Value.Contains(p.Handle))
			{
				float sqrMagnitude = (transitionPoint.transform.position - p.Hero.transform.position).sqrMagnitude;
				if (sqrMagnitude < num)
				{
					num = sqrMagnitude;
					result = transitionPoint;
				}
			}
		}
		return result;
	}

	internal void Disable(InteractableBase source)
	{
		contacts.Remove(source);
	}

	internal void Retire(PlayerSlot p)
	{
		foreach (ContactOccupancy value in contacts.Values)
		{
			value.Retire(p.Handle);
		}
	}

	internal void Clear()
	{
		contacts.Clear();
		pickups.Clear();
		Array.Clear(present, 0, 8);
	}
}
