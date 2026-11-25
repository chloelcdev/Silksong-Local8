namespace Local8.Silksong.Core;

internal interface IActorLifetime
{
	bool IsCurrent(ActorHandle actor);
}
