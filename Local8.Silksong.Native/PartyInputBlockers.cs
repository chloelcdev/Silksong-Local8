using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace Local8.Silksong.Native;

// Full-screen pop-ups ("tool acquired" ToolTutorialMsg, skill SkillGetMsg, UI messages) and scene
// scripts that freeze the hero (AddHeroInputBlocker, e.g. the "lost fleas" screen) block input on
// one Hornet only — whichever context triggered them — so the other player kept running around
// behind the screen. Such blockers are now applied to and lifted from every Hornet together.
// NPC conversation blockers and the mod's own blockers (plain objects) are left alone.
internal static class PartyInputBlockers
{
	private static int forwarding;

	private static string? Kind(LocalSession s, object? token)
	{
		if (token == null)
		{
			return null;
		}
		string name = token.GetType().Name;
		if (name.EndsWith("Msg") || name.Contains("UIMsg"))
		{
			return name;
		}
		if (token is GameObject gameObject && (bool)gameObject && s.Resolve(gameObject) == null && (FsmOrigins.ExecutingAction is AddHeroInputBlocker || FsmOrigins.ExecutingAction is RemoveHeroInputBlocker))
		{
			return "script " + gameObject.name;
		}
		return null;
	}

	internal static void AddPostfix(HeroController __instance, object blocker)
	{
		Forward(__instance, blocker, add: true);
	}

	internal static void RemovePostfix(HeroController __instance, object blocker)
	{
		Forward(__instance, blocker, add: false);
	}

	private static void Forward(HeroController hero, object blocker, bool add)
	{
		if (forwarding > 0 || SequenceMirror.Replaying || ShadowScripts.Driving)
		{
			return;
		}
		LocalSession? active = LocalSession.Active;
		if (active == null || !active.Bound || active.Count < 2)
		{
			return;
		}
		string? text = Kind(active, blocker);
		PlayerSlot? playerSlot = active.Resolve(hero);
		if (text == null || playerSlot == null)
		{
			return;
		}
		forwarding++;
		try
		{
			int num = 0;
			foreach (PlayerSlot slot in active.Slots)
			{
				if (slot == playerSlot || !slot.Requested || !slot.Ready || !active.IsCurrent(slot) || !slot.Hero)
				{
					continue;
				}
				using (active.Context.Enter(slot))
				{
					if (add)
					{
						slot.Hero.AddInputBlocker(blocker);
					}
					else
					{
						slot.Hero.RemoveInputBlocker(blocker);
					}
				}
				num++;
			}
			if (num > 0)
			{
				active.ReportFlow("input", (add ? "pop-up/script blocked input (" : "pop-up/script released input (") + text + ") on P" + (playerSlot.Index + 1) + "; applied to " + num + " other Hornet(s)", playerSlot.Index + 1);
			}
		}
		finally
		{
			forwarding--;
		}
	}
}
