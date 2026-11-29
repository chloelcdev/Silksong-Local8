using InControl;
using UnityEngine;

namespace Local8.Silksong.Native;

// DialogueBox advances (and cutscenes skip) on InputHandler.WasSkipButtonPressed, which reads one
// HeroActions set: the current context's, further filtered by menu ownership. In co-op only one
// player could advance a conversation (in the Chapel Maid intro neither could reliably). Any joined
// player pressing an advance button now counts.
internal static class PartyDialogueInput
{
	private static float lastLog = -100f;

	private static bool Pressed(HeroActions a)
	{
		if (!a.MenuSubmit.WasPressed && !a.MenuCancel.WasPressed && !a.Jump.WasPressed && !a.Attack.WasPressed && !a.Cast.WasPressed && !a.Dash.WasPressed && !a.SuperDash.WasPressed && !a.QuickCast.WasPressed)
		{
			return a.DreamNail.WasPressed;
		}
		return true;
	}

	// Postfix on InputHandler.get_WasSkipButtonPressed.
	internal static void SkipPostfix(InputHandler __instance, ref bool __result)
	{
		if (__result)
		{
			return;
		}
		LocalSession? active = LocalSession.Active;
		if (active == null || !active.Bound || active.Count < 2 || active.PanelOpen)
		{
			return;
		}
		foreach (PlayerSlot slot in active.Slots)
		{
			if (!slot.Requested || !slot.Ready || !active.IsCurrent(slot) || slot.Actions == null || slot.Actions == __instance.inputActions)
			{
				continue;
			}
			if (Pressed(slot.Actions))
			{
				__result = true;
				if (Time.unscaledTime - lastLog > 3f)
				{
					lastLog = Time.unscaledTime;
					active.ReportFlow("dialogue", "advance/skip accepted from this player's controls", slot.Index + 1);
				}
				return;
			}
		}
	}
}
