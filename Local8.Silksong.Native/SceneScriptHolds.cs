using System.Collections.Generic;
using HutongGames.PlayMaker;
using UnityEngine;

namespace Local8.Silksong.Native;

// A scene/NPC script (e.g. the Chapel Maid's "Churchkeeper Intro Scene" Control FSM) that takes
// "the hero" out of control only reaches the one player it is routed to. In solo that freezes the
// game's only Hornet for the whole sequence; in co-op the other player stayed free and could start
// the same NPC's normal conversation mid-script. Both conversations share the single DialogueBox,
// the script's end never fired, and both players were left without control (softlock, then hang).
// While a scene script holds any player, other players may not start interactions.
internal static class SceneScriptHolds
{
	private sealed class Hold
	{
		internal Fsm Fsm;

		internal string Name;

		internal float Since;
	}

	private static readonly Dictionary<PlayerSlot, Hold> holds = new Dictionary<PlayerSlot, Hold>();

	private static float lastBlockLog = -100f;

	internal static void Note(LocalSession session, PlayerSlot receiver, Fsm fsm, string method)
	{
		if (!method.StartsWith("Relinquish") || fsm == null || !fsm.GameObject || ShadowScripts.Driving || ShadowScripts.IsShadow(fsm))
		{
			return;
		}
		// The player's own hero FSMs (dash, bind, ...) and NPC talk prompts are not scene scripts.
		if (session.Resolve(fsm.GameObject) != null || session.InteractionRouting.HasBinding(fsm))
		{
			return;
		}
		string name = fsm.GameObject.name + "/" + fsm.Name;
		if (holds.TryGetValue(receiver, out Hold value) && value.Fsm == fsm)
		{
			return;
		}
		holds[receiver] = new Hold
		{
			Fsm = fsm,
			Name = name,
			Since = Time.unscaledTime
		};
		session.ReportFlow("sequence", "scene script holds this player: " + name + " (" + method + ")", receiver.Index + 1);
		SequenceMirror.Begin(session, fsm, "script took P" + (receiver.Index + 1) + "'s control", relinquishing: true, receiver);
	}

	private static bool Current(LocalSession session, PlayerSlot p, Hold hold)
	{
		if (session.IsCurrent(p) && (bool)p.Hero && p.Hero.controlReqlinquished && hold.Fsm != null && (bool)hold.Fsm.GameObject && hold.Fsm.GameObject.activeInHierarchy)
		{
			return !hold.Fsm.Finished;
		}
		return false;
	}

	// Name of the script holding some player other than `actor`, or null.
	internal static string? HeldBy(LocalSession session, PlayerSlot? actor)
	{
		List<PlayerSlot>? stale = null;
		string? result = null;
		foreach (KeyValuePair<PlayerSlot, Hold> hold in holds)
		{
			if (!Current(session, hold.Key, hold.Value))
			{
				(stale ?? (stale = new List<PlayerSlot>())).Add(hold.Key);
			}
			else if (hold.Key != actor && result == null)
			{
				result = "P" + (hold.Key.Index + 1) + " held by " + hold.Value.Name;
			}
		}
		if (stale != null)
		{
			foreach (PlayerSlot item in stale)
			{
				session.ReportFlow("sequence", "scene script released this player after " + (Time.unscaledTime - holds[item].Since).ToString("0.0") + " s: " + holds[item].Name, item.Index + 1);
				holds.Remove(item);
			}
		}
		return result;
	}

	// Harmony prefix on InteractableBase.QueueInteraction (all interactions funnel through it).
	internal static bool QueuePrefix(InteractableBase __instance)
	{
		LocalSession? active = LocalSession.Active;
		if (active == null || !active.Bound || holds.Count == 0)
		{
			return true;
		}
		PlayerSlot? actor = active.Context.Current ?? active.Primary;
		string? text = HeldBy(active, actor);
		if (text == null)
		{
			return true;
		}
		if (Time.unscaledTime - lastBlockLog > 2f)
		{
			lastBlockLog = Time.unscaledTime;
			active.ReportFlow("sequence", "blocked interaction with " + (__instance ? __instance.name : "?") + " while " + text, (actor?.Index ?? 0) + 1);
		}
		return false;
	}

	internal static string? HolderOf(PlayerSlot p)
	{
		if (!holds.TryGetValue(p, out Hold value))
		{
			return null;
		}
		return value.Name;
	}

	internal static void Clear()
	{
		holds.Clear();
	}
}
