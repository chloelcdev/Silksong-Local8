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
