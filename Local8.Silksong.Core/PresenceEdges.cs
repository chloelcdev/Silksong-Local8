using System;

namespace Local8.Silksong.Core;

internal sealed class PresenceEdges
{
	private readonly IActorLifetime lifetime;

	private readonly ActorHandle[] previous = new ActorHandle[8];

	internal PresenceEdges(IActorLifetime lifetime)
	{
		this.lifetime = lifetime;
	}

	internal byte Update(ActorHandle[] current)
	{
		if (current.Length != 8)
		{
			throw new ArgumentException("Expected eight slots.", "current");
		}
		byte b = 0;
		for (int i = 0; i < 8; i++)
		{
			ActorHandle actorHandle = current[i];
			if (actorHandle.Slot != i || !lifetime.IsCurrent(actorHandle))
			{
				previous[i] = default;
				continue;
			}
			if (previous[i] != actorHandle)
			{
				b |= (byte)(1 << i);
			}
			previous[i] = actorHandle;
		}
		return b;
	}
}
