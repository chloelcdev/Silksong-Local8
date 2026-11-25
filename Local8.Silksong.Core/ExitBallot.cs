using System;

namespace Local8.Silksong.Core;

internal sealed class ExitBallot
{
	private readonly IActorLifetime lifetime;

	private readonly ActorHandle[] actors = new ActorHandle[8];

	private readonly string?[] destinations = new string[8];

	private readonly long[] order = new long[8];

	private readonly long[] destinationOrder = new long[8];

	private long sequence;

	private double elapsed;

	private double duration;

	internal int Count { get; private set; }

	internal double Remaining => Math.Max(0.0, duration - elapsed);

	internal double Progress
	{
		get
		{
			if (!(duration <= 0.0))
			{
				return PartyMath.Clamp(elapsed / duration, 0.0, 1.0);
			}
			return 0.0;
		}
	}

	internal ExitBallot(IActorLifetime lifetime)
	{
		this.lifetime = lifetime;
	}

	internal bool Contains(ActorHandle actor)
	{
		if ((uint)actor.Slot < 8u && destinations[actor.Slot] != null && actors[actor.Slot] == actor)
		{
			return lifetime.IsCurrent(actor);
		}
		return false;
	}

	internal bool Add(ActorHandle actor, string destination, double wait)
	{
		if (!lifetime.IsCurrent(actor) || (uint)actor.Slot >= 8u || string.IsNullOrEmpty(destination) || double.IsNaN(wait) || double.IsInfinity(wait) || wait < 0.0 || wait > 45.0 || sequence == long.MaxValue)
		{
			return false;
		}
		if (destinations[actor.Slot] != null)
		{
			return false;
		}
		if (Count == 0)
		{
			elapsed = 0.0;
			duration = wait;
		}
		long num = ++sequence;
		long num2 = num;
		for (int i = 0; i < 8; i++)
		{
			if (destinations[i] == destination)
			{
				num2 = destinationOrder[i];
				break;
			}
		}
		actors[actor.Slot] = actor;
		destinations[actor.Slot] = destination;
		order[actor.Slot] = num;
		destinationOrder[actor.Slot] = num2;
		Count++;
		return true;
	}

	internal void Remove(ActorHandle actor)
	{
		if ((uint)actor.Slot < 8u && actors[actor.Slot] == actor)
		{
			Remove(actor.Slot);
		}
	}

	private void Remove(int i)
	{
		if (destinations[i] != null)
		{
			destinations[i] = null;
			actors[i] = default;
			order[i] = (destinationOrder[i] = 0L);
			Count--;
			if (Count == 0)
			{
				elapsed = (duration = 0.0);
			}
		}
	}

	internal bool Tick(byte eligible, double delta, bool advance, out ActorHandle winner, double speedPerCompanion = 0.0)
	{
		winner = default;
		for (int i = 0; i < 8; i++)
		{
			if (destinations[i] != null && ((eligible & (1 << i)) == 0 || !lifetime.IsCurrent(actors[i])))
			{
				Remove(i);
			}
		}
		if (Count == 0)
		{
			return false;
		}
		if (!advance)
		{
			return false;
		}
		int num = -1;
		int num2 = 0;
		for (int j = 0; j < 8; j++)
		{
			if (destinations[j] == null)
			{
				continue;
			}
			int num3 = 0;
			for (int k = 0; k < 8; k++)
			{
				if (destinations[k] == destinations[j])
				{
					num3++;
				}
			}
			if (num3 > num2 || (num3 == num2 && (num < 0 || destinationOrder[j] < destinationOrder[num] || (destinationOrder[j] == destinationOrder[num] && order[j] < order[num]))))
			{
				num = j;
				num2 = num3;
			}
		}
		if (num < 0)
		{
			return false;
		}
		if (delta >= 0.0 && PartyMath.Finite(delta))
		{
			double num4 = (PartyMath.Finite(speedPerCompanion) ? PartyMath.Clamp(speedPerCompanion, 0.0, 3.0) : 0.0);
			elapsed = Math.Min(duration, elapsed + delta * (1.0 + num4 * (double)(num2 - 1)));
		}
		int num5 = 0;
		for (int l = 0; l < 8; l++)
		{
			if ((eligible & (1 << l)) != 0)
			{
				num5++;
			}
		}
		if (elapsed < duration && Count < num5)
		{
			return false;
		}
		winner = actors[num];
		return true;
	}

	internal void Clear()
	{
		Array.Clear(actors, 0, 8);
		Array.Clear(destinations, 0, 8);
		Array.Clear(order, 0, 8);
		Array.Clear(destinationOrder, 0, 8);
		Count = 0;
		elapsed = (duration = 0.0);
	}

	internal object Snapshot()
	{
		object[] array = new object[Count];
		int num = 0;
		for (int i = 0; i < 8; i++)
		{
			if (destinations[i] != null)
			{
				array[num++] = new
				{
					player = actors[i].Slot + 1,
					generation = actors[i].Generation,
					destination = destinations[i],
					firstChoice = destinationOrder[i],
					arrival = order[i]
				};
			}
		}
		return new
		{
			count = Count,
			remaining = Remaining,
			votes = array
		};
	}
}
