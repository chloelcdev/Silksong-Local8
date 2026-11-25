namespace Local8.Silksong.Core;

internal sealed class ActorDamageCooldown
{
	private readonly ActorHandle[] owners = new ActorHandle[8];

	private readonly double[] expires = new double[8];

	internal void Set(ActorHandle actor, double until)
	{
		owners[actor.Slot] = actor;
		expires[actor.Slot] = until;
	}

	internal bool Blocks(ActorHandle actor, double now)
	{
		if (owners[actor.Slot] == actor)
		{
			return now < expires[actor.Slot];
		}
		return false;
	}
}
