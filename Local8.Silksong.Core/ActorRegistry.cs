using System;
using System.Collections.Generic;

namespace Local8.Silksong.Core;

internal sealed class ActorRegistry<T> : IActorLifetime where T : class
{
	internal const int Capacity = 8;

	private readonly Guid session = Guid.NewGuid();

	private readonly T?[] bodies = new T[8];

	private readonly Guid[] identities = new Guid[8];

	private readonly uint[] generations = new uint[8];

	private readonly Dictionary<T, ActorHandle> owners = new Dictionary<T, ActorHandle>(ReferenceComparer<T>.Instance);

	internal int Count { get; private set; }

	internal ActorHandle Register(int slot, Guid identity, T actor)
	{
		if ((uint)slot >= 8u)
		{
			throw new ArgumentOutOfRangeException("slot");
		}
		if (identity == Guid.Empty)
		{
			throw new ArgumentException("A player needs a stable identity.", "identity");
		}
		if (actor == null)
		{
			throw new ArgumentNullException("actor");
		}
		if (bodies[slot] != null)
		{
			throw new InvalidOperationException("Slot already occupied.");
		}
		if (owners.ContainsKey(actor))
		{
			throw new InvalidOperationException("Body already registered.");
		}
		for (int i = 0; i < 8; i++)
		{
			if (bodies[i] != null && identities[i] == identity)
			{
				throw new InvalidOperationException("Player identity already active.");
			}
		}
		if (generations[slot] == uint.MaxValue)
		{
			throw new InvalidOperationException("Body generation exhausted.");
		}
		ActorHandle actorHandle = new ActorHandle(session, slot, generations[slot] + 1);
		owners.Add(actor, actorHandle);
		generations[slot] = actorHandle.Generation;
		identities[slot] = identity;
		bodies[slot] = actor;
		Count++;
		return actorHandle;
	}

	internal bool TryGet(ActorHandle handle, out T? actor)
	{
		if (handle.Session == session && (uint)handle.Slot < 8u && handle.Generation == generations[handle.Slot] && bodies[handle.Slot] != null)
		{
			actor = bodies[handle.Slot];
			return true;
		}
		actor = null;
		return false;
	}

	internal bool TryResolve(T body, out ActorHandle handle)
	{
		return owners.TryGetValue(body, out handle);
	}

	public bool IsCurrent(ActorHandle actor)
	{
		T actor2;
		return TryGet(actor, out actor2);
	}

	internal bool Retire(ActorHandle handle)
	{
		if (!TryGet(handle, out T actor))
		{
			return false;
		}
		owners.Remove(actor);
		bodies[handle.Slot] = null;
		identities[handle.Slot] = Guid.Empty;
		Count--;
		return true;
	}

	internal void Clear()
	{
		owners.Clear();
		Array.Clear(bodies, 0, bodies.Length);
		Array.Clear(identities, 0, identities.Length);
		Count = 0;
	}
}
