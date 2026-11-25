using System;
using System.Collections.Generic;

namespace Local8.Silksong.Core;

internal sealed class ContactOccupancy
{
	private readonly IActorLifetime lifetime;

	private readonly Dictionary<ActorHandle, HashSet<int>> contacts = new Dictionary<ActorHandle, HashSet<int>>();

	internal int PlayerCount => contacts.Count;

	internal ContactOccupancy(IActorLifetime lifetime)
	{
		this.lifetime = lifetime ?? throw new ArgumentNullException("lifetime");
	}

	internal OccupancyChange Enter(ActorHandle actor, int colliderId)
	{
		if (actor.Session == Guid.Empty || actor.Generation == 0 || (uint)actor.Slot >= 8u)
		{
			throw new ArgumentException("Invalid body handle.", "actor");
		}
		int count = contacts.Count;
		if (!lifetime.IsCurrent(actor))
		{
			return new OccupancyChange(count, count);
		}
		if (!contacts.TryGetValue(actor, out HashSet<int> value))
		{
			contacts.Add(actor, value = new HashSet<int>());
		}
		value.Add(colliderId);
		return new OccupancyChange(count, contacts.Count);
	}

	internal OccupancyChange Exit(ActorHandle actor, int colliderId)
	{
		int count = contacts.Count;
		if (contacts.TryGetValue(actor, out HashSet<int> value) && value.Remove(colliderId) && value.Count == 0)
		{
			contacts.Remove(actor);
		}
		return new OccupancyChange(count, contacts.Count);
	}

	internal OccupancyChange Retire(ActorHandle actor)
	{
		int count = contacts.Count;
		contacts.Remove(actor);
		return new OccupancyChange(count, contacts.Count);
	}

	internal bool Contains(ActorHandle actor)
	{
		if (lifetime.IsCurrent(actor))
		{
			return contacts.ContainsKey(actor);
		}
		return false;
	}

	internal void Clear()
	{
		contacts.Clear();
	}
}
