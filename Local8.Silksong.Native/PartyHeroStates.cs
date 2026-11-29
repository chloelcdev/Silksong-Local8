namespace Local8.Silksong.Native;

// Scene scripts set story "presentation" states on the hero with SetHeroCState, e.g. fakeHurt on the
// walk up to the Chapel Maid (wounded Hornet: "Weak Walk Faster", idle shiver). That goes to
// HeroController.instance only, so P1 limped and shivered while P2 ran normally. These states are
// forwarded to every Hornet when a scene (non-Hornet) script sets them.
internal static class PartyHeroStates
{
	private static readonly string[] Shared = new string[2] { "fakeHurt", "inWalkZone" };

	private static readonly System.Collections.Generic.Dictionary<string, float> logged = new System.Collections.Generic.Dictionary<string, float>();

	private static int forwarding;

	// Postfix on HeroController.SetCState(string, bool).
	// Last value a scene script set for each shared state in the current room; Hornets that arrive or
	// join later are brought in line by Tick.
	private static readonly System.Collections.Generic.Dictionary<string, bool> desired = new System.Collections.Generic.Dictionary<string, bool>();

	private static string desiredScene = "";

	// (state, Hornet) pairs already brought in line for the current desired value: each Hornet is
	// synced once, so native code clearing the state later (e.g. resting) is never fought.
	private static readonly System.Collections.Generic.HashSet<string> synced = new System.Collections.Generic.HashSet<string>();

	internal static void Tick(LocalSession s)
	{
		if (desired.Count == 0 || !s.Bound || s.Count < 2)
		{
			return;
		}
		if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != desiredScene)
		{
			desired.Clear();
			synced.Clear();
			return;
		}
		forwarding++;
		try
		{
			foreach (System.Collections.Generic.KeyValuePair<string, bool> item in desired)
			{
				foreach (PlayerSlot slot in s.Slots)
				{
					if (!slot.Requested || !slot.Ready || !s.IsCurrent(slot) || !slot.Hero || !synced.Add(item.Key + "|" + slot.Handle.Generation + "|" + slot.Index))
					{
						continue;
					}
					if (slot.Hero.GetCState(item.Key) != item.Value)
					{
						using (s.Context.Enter(slot))
						{
							slot.Hero.SetCState(item.Key, item.Value);
						}
						s.ReportFlow("hero-state", "brought " + item.Key + "=" + item.Value + " in line with the room's scene state", slot.Index + 1);
					}
				}
			}
		}
		finally
		{
			forwarding--;
		}
	}

	internal static void SetCStatePostfix(HeroController __instance, string stateName, bool value)
	{
		if (forwarding > 0 || ShadowScripts.Driving)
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
		// Diagnostic: every hero state a scene script sets (rate-limited per state/player/value).
		if (playerSlot != null && machine != null && (bool)machine.GameObject && active.Resolve(machine.GameObject) == null)
		{
			string key = stateName + playerSlot.Index + value;
			float unscaledTime = UnityEngine.Time.unscaledTime;
			if (!logged.TryGetValue(key, out float last) || unscaledTime - last > 10f)
			{
				logged[key] = unscaledTime;
				active.ReportFlow("hero-state", "scene script " + machine.GameObject.name + "/" + machine.Name + " state=" + machine.ActiveStateName + " set " + stateName + "=" + value, playerSlot.Index + 1);
			}
		}
		if (System.Array.IndexOf(Shared, stateName) < 0)
		{
			return;
		}
		if (playerSlot == null || (machine != null && (bool)machine.GameObject && active.Resolve(machine.GameObject) != null))
		{
			return;
		}
		desired[stateName] = value;
		desiredScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
		synced.RemoveWhere((string k) => k.StartsWith(stateName + "|"));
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
