using System.Collections.Generic;
using System.Diagnostics;
using GlobalEnums;
using UnityEngine;

namespace Local8.Silksong.Native;

// Quiet breadcrumbs for "players vanished / reappeared somewhere else" reports (e.g. the Tut_01 left
// doorway glitch, where neither a party exit nor a mod recovery logged anything). Records who hid or
// showed a Hornet's body and from where, door contacts and native hazard deaths/respawns. All lines
// are rate-limited per subject.
internal static class MovementDiagnostics
{
	private static readonly Dictionary<string, float> last = new Dictionary<string, float>();

	private static bool Due(string key, float interval)
	{
		float unscaledTime = Time.unscaledTime;
		if (last.TryGetValue(key, out float value) && unscaledTime - value < interval)
		{
			return false;
		}
		last[key] = unscaledTime;
		return true;
	}

	private static string Caller(int skip)
	{
		StackTrace stackTrace = new StackTrace(skip, fNeedFileInfo: false);
		List<string> list = new List<string>();
		for (int i = 0; i < stackTrace.FrameCount && list.Count < 3; i++)
		{
			System.Reflection.MethodBase method = stackTrace.GetFrame(i).GetMethod();
			if (method != null && method.DeclaringType != null && method.DeclaringType.Namespace?.StartsWith("Local8") == true)
			{
				list.Add(method.DeclaringType.Name + "." + method.Name);
			}
		}
		if (list.Count != 0)
		{
			return string.Join(" < ", list);
		}
		return "native";
	}

	internal static void Veil(GameObject? body, bool hidden)
	{
		LocalSession? active = LocalSession.Active;
		if (active == null || !body)
		{
			return;
		}
		PlayerSlot? playerSlot = active.Resolve(body);
		string text = (playerSlot != null) ? ("P" + (playerSlot.Index + 1)) : body.name;
		if (Due("veil:" + text + hidden, 0.5f))
		{
			active.ReportFlow("visibility", (hidden ? "hid " : "showed ") + text + " body via " + Caller(3), (playerSlot?.Index ?? (-1)) + 1);
		}
	}

	internal static void DoorTouched(TransitionPoint __instance, Collider2D movingObj)
	{
		LocalSession? active = LocalSession.Active;
		if (active == null || !active.Bound || !__instance || !movingObj)
		{
			return;
		}
		PlayerSlot? playerSlot = active.Resolve(movingObj);
		if (playerSlot != null && Due("door:" + __instance.GetInstanceID() + ":" + playerSlot.Index, 3f))
		{
			active.ReportFlow("door", "touched " + __instance.name + " target=" + __instance.targetScene + "/" + __instance.entryPoint + " at " + playerSlot.Hero.transform.position.ToString("F1"), playerSlot.Index + 1);
		}
	}

	internal static void HazardDeath(HeroController __instance, HazardType hazardType)
	{
		LocalSession? active = LocalSession.Active;
		PlayerSlot? playerSlot = active?.Resolve(__instance);
		if (active != null && playerSlot != null && Due("hazard:" + playerSlot.Index, 1f))
		{
			active.ReportFlow("hazard", "native hazard death (" + hazardType + ") at " + __instance.transform.position.ToString("F1"), playerSlot.Index + 1);
		}
	}

	// HeroDownAttack.OnTriggerEnter2D prefix. A down-attack bounces off anything on the HERO_ATTACK layer
	// (meant for the player's own projectiles/tools). Two Hornets overlapping and attacking together
	// (always the case with the MirrorPrimaryInput testing option) touched each other's attack hitboxes
	// on the first frame and both bounced instantly. Another player's attack is not a pogo target.
	internal static bool DownAttackContact(HeroDownAttack __instance, Collider2D otherCollider)
	{
		LocalSession? active = LocalSession.Active;
		if (active == null || !active.Bound || active.Count < 2 || !otherCollider || otherCollider.gameObject.layer != (int)PhysLayers.HERO_ATTACK)
		{
			return true;
		}
		PlayerSlot? playerSlot = active.Resolve(__instance);
		PlayerSlot? playerSlot2 = active.Resolve(otherCollider);
		if (playerSlot == null || playerSlot2 == null || playerSlot == playerSlot2)
		{
			return true;
		}
		if (Due("downbounce:" + playerSlot.Index, 5f))
		{
			active.ReportFlow("combat", "ignored down-attack bounce off P" + (playerSlot2.Index + 1) + "'s attack (" + otherCollider.name + ")", playerSlot.Index + 1);
		}
		return false;
	}

	internal static void HazardRespawn(HeroController __instance)
	{
		LocalSession? active = LocalSession.Active;
		PlayerSlot? playerSlot = active?.Resolve(__instance);
		if (active != null && playerSlot != null && Due("respawn:" + playerSlot.Index, 1f))
		{
			active.ReportFlow("hazard", "native hazard respawn from " + __instance.transform.position.ToString("F1"), playerSlot.Index + 1);
		}
	}
}
