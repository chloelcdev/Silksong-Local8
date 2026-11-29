namespace Local8.Silksong.Native;

// Scene scripts set story "presentation" states on the hero with SetHeroCState, e.g. fakeHurt on the
// walk up to the Chapel Maid (wounded Hornet: "Weak Walk Faster", idle shiver). That goes to
// HeroController.instance only, so P1 limped and shivered while P2 ran normally. These states are
// forwarded to every Hornet when a scene (non-Hornet) script sets them.
internal static class PartyHeroStates
{
	private static readonly string[] Shared = new string[1] { "fakeHurt" };

	private static int forwarding;

	// Postfix on HeroController.SetCState(string, bool).
	internal static void SetCStatePostfix(HeroController __instance, string stateName, bool value)
	{
		if (forwarding > 0 || System.Array.IndexOf(Shared, stateName) < 0)
		{
			return;
		}
		LocalSession? active = LocalSession.Active;
		if (active == null || !active.Bound || active.Count < 2)
		{
			return;
		}
		PlayerSlot? playerSlot = active.Resolve(__instance);
		HutongGames.PlayMaker.Fsm? machine = FsmOrigins.ExecutingMachine;
		if (playerSlot == null || (machine != null && (bool)machine.GameObject && active.Resolve(machine.GameObject) != null))
		{
			return;
		}
		forwarding++;
		try
		{
			int num = 0;
			foreach (PlayerSlot slot in active.Slots)
			{
				if (slot == playerSlot || !slot.Requested || !slot.Ready || !active.IsCurrent(slot) || !slot.Hero || slot.Hero.GetCState(stateName) == value)
				{
					continue;
				}
				using (active.Context.Enter(slot))
				{
					slot.Hero.SetCState(stateName, value);
				}
				num++;
			}
			if (num > 0)
			{
				active.ReportFlow("hero-state", stateName + "=" + value + " set on P" + (playerSlot.Index + 1) + " by " + ((machine == null) ? "native code" : (machine.GameObject?.name + "/" + machine.Name)) + "; applied to " + num + " other Hornet(s)", playerSlot.Index + 1);
			}
		}
		finally
		{
			forwarding--;
		}
	}
}
