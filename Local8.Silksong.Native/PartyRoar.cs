using HutongGames.PlayMaker;
using UnityEngine;

namespace Local8.Silksong.Native;

// Boss roars brace "the hero" with ROAR ENTER and release it with ROAR EXIT, both sent to
// GameManager.hero_ctrl / HeroController.instance. Those follow whichever player context the boss
// script happens to run in, so the enter could reach P1 and the exit P2: P1 then stayed braced in
// "Roar and Wound States / Lock Grounded" until something hit her (first-boss intro, plant summon).
// Roar lock messages sent to any Hornet are forwarded to every other Hornet, so everyone braces and
// everyone is released together.
internal static class PartyRoar
{
	private static int forwarding;

	private static bool Relevant(string? eventName)
	{
		if (!(eventName == "ROAR ENTER") && !(eventName == "ROAR EXIT"))
		{
			return eventName == "ROAR WOUND CANCEL";
		}
		return true;
	}

	// Postfix on FSMUtility.SendEventToGameObject(GameObject, string, bool).
	internal static void NamedPostfix(GameObject go, string eventName, bool isRecursive)
	{
		Forward(go, eventName, isRecursive);
	}

	// Postfix on FSMUtility.SendEventToGameObject(GameObject, FsmEvent, bool).
	internal static void EventPostfix(GameObject go, FsmEvent ev, bool isRecursive)
	{
		Forward(go, ev?.Name, isRecursive);
	}

	private static void Forward(GameObject go, string? eventName, bool isRecursive)
	{
		if (forwarding > 0 || ShadowScripts.Driving || !Relevant(eventName) || !go)
		{
			return;
		}
		LocalSession? active = LocalSession.Active;
		if (active == null || !active.Bound || active.Count < 2)
		{
			return;
		}
		PlayerSlot? playerSlot = active.Resolve(go);
		if (playerSlot == null || playerSlot.Hero.gameObject != go)
		{
			return;
		}
		forwarding++;
		try
		{
			int num = 0;
			foreach (PlayerSlot slot in active.Slots)
			{
				if (slot == playerSlot || !slot.Requested || !slot.Ready || !active.IsCurrent(slot) || !slot.Hero || slot.Down)
				{
					continue;
				}
				using (active.Context.Enter(slot))
				{
					FSMUtility.SendEventToGameObject(slot.Hero.gameObject, eventName, isRecursive);
				}
				num++;
			}
			if (num > 0)
			{
				active.ReportFlow("roar", eventName + " sent to P" + (playerSlot.Index + 1) + " forwarded to " + num + " other Hornet(s)", playerSlot.Index + 1);
			}
		}
		finally
		{
			forwarding--;
		}
	}
}
