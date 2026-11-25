namespace Local8.Silksong.Native;

internal readonly struct PooledSpawnSource
{
	internal readonly LocalSession? Session;

	internal readonly PlayerSlot? Player;

	private readonly ActorPreparation identity;

	private readonly HeroActions? actions;

	internal bool Current
	{
		get
		{
			if (Session != null && Player != null && LocalSession.Active == Session && identity.Current && Player.Requested)
			{
				return Player.Actions == actions;
			}
			return false;
		}
	}

	internal PooledSpawnSource(LocalSession session, PlayerSlot player)
	{
		Session = session;
		Player = player;
		identity = new ActorPreparation(session, player);
		actions = player.Actions;
	}

	internal static PooledSpawnSource Capture(LocalSession? s)
	{
		PlayerSlot playerSlot = NativeHooks.NailArtOwner(s, FsmOrigins.ExecutingMachine) ?? s?.Context.Current;
		if (s == null || playerSlot == null || s.Context.IsTargetSelection || !s.IsCurrent(playerSlot))
		{
			return default;
		}
		return new PooledSpawnSource(s, playerSlot);
	}
}
