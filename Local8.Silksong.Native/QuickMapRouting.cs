namespace Local8.Silksong.Native;

// The quick-map FSM listens on the shared InputHandler, which outside a player context reads P1's
// actions, so only P1 could open it. Give the listener to whichever extra player presses QuickMap,
// and keep it theirs while they hold the button so the map stays open and closes on their release.
internal static class QuickMapRouting
{
	private static PlayerSlot? owner;

	private static LocalSession? ownerSession;

	internal static PlayerSlot? Owner(LocalSession s)
	{
		if (owner != null)
		{
			if (ownerSession == s && owner.Requested && s.IsCurrent(owner) && owner.Actions != null && (owner.Actions.QuickMap.IsPressed || owner.Actions.QuickMap.WasReleased))
			{
				return owner;
			}
			owner = null;
			ownerSession = null;
		}
		if (s.Count < 2 || !s.GameplayAllowed || s.Transitions.Pending)
		{
			return null;
		}
		HeroActions? primary = s.Primary.Actions;
		if (primary != null && primary.QuickMap.IsPressed)
		{
			return null;
		}
		foreach (PlayerSlot p in s.Slots)
		{
			if (p.Index == 0 || !p.Requested || !s.IsCurrent(p) || p.Actions == null || !p.Alive || !p.Connected || p.Suspended || p.WaitingForExit || s.Rescue.IsGhost(p))
			{
				continue;
			}
			if (p.Actions.QuickMap.WasPressed)
			{
				owner = p;
				ownerSession = s;
				s.ReportFlow("quickmap", "quick map listener routed", p.Index + 1);
				return p;
			}
		}
		return null;
	}
}
