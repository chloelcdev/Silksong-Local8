namespace Local8.Silksong.Native;

internal readonly struct AlliedSlash
{
	internal readonly PlayerSlot Player;

	internal readonly ActorPreparation Identity;

	internal readonly object Attack;

	internal readonly object Damager;

	internal readonly float Direction;

	internal readonly bool Active;

	internal AlliedSlash(LocalSession s, PlayerSlot p, object attack, object damager, float direction, bool active)
		: this(p, new ActorPreparation(s, p), attack, damager, direction, active)
	{
	}

	internal AlliedSlash(PlayerSlot p, ActorPreparation identity, object attack, object damager, float direction, bool active)
	{
		Player = p;
		Identity = identity;
		Attack = attack;
		Damager = damager;
		Direction = direction;
		Active = active;
	}
}
