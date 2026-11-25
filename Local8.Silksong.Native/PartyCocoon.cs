using System;
using System.Collections.Generic;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

// The silk cocoon (HeroCorpse*) fields are partitioned per player (PlayerDataPartition.LocalFields),
// and the native death always runs on P1, so the cocoon lives in P1's (= world) PlayerData.
// HeroController.CocoonBroken reads/clears only the *breaker's* playerData. When another player
// breaks it, their copy holds no pool (no rosaries) and P1's record is never cleared, so the
// cocoon respawns forever. Before the native method runs, move the cocoon onto the breaker's
// data and clear every other copy, so the native code pays out once and the record is gone.
internal static class PartyCocoon
{
	internal static void BrokenPrefix(HeroController __instance)
	{
		LocalSession? s = LocalSession.Active;
		if (s == null || !__instance)
		{
			return;
		}
		try
		{
			Consolidate(s, __instance.playerData);
		}
		catch (Exception ex)
		{
			s.ReportFlow("cocoon", "consolidate failed: " + ex.GetType().Name + " " + ex.Message);
		}
	}

	private static void Consolidate(LocalSession s, PlayerData? breaker)
	{
		if (breaker == null)
		{
			return;
		}
		List<PlayerData> all = new List<PlayerData>();
		HashSet<PlayerData> seen = new HashSet<PlayerData>(ReferenceComparer<PlayerData>.Instance);
		void Add(PlayerData? d)
		{
			if (d != null && seen.Add(d))
			{
				all.Add(d);
			}
		}
		Add(s.Primary?.Data);
		foreach (PlayerSlot slot in s.Slots)
		{
			Add(slot?.Data);
		}
		Add(PlayerData.instance);
		Add(s.Manager ? s.Manager.playerData : null);
		Add(breaker);
		string scene = (GameManager.instance ? GameManager.instance.GetSceneNameString() : "") ?? "";
		PlayerData? owner = null;
		// Prefer a cocoon in the current room (the one being hit), P1/world first.
		foreach (PlayerData d in all)
		{
			if (!string.IsNullOrEmpty(d.HeroCorpseScene) && d.HeroCorpseScene == scene)
			{
				owner = d;
				break;
			}
		}
		// Remote recovery (ReturnCocoon item): fall back to whichever copy still has a cocoon.
		if (owner == null)
		{
			foreach (PlayerData d in all)
			{
				if (!string.IsNullOrEmpty(d.HeroCorpseScene))
				{
					owner = d;
					break;
				}
			}
		}
		if (owner == null)
		{
			return;
		}
		string corpseScene = owner.HeroCorpseScene;
		int pool = owner.HeroCorpseMoneyPool;
		byte[] guid = owner.HeroCorpseMarkerGuid;
		bool ownerSpool = owner.IsSilkSpoolBroken;
		foreach (PlayerData d in all)
		{
			if (d != breaker && (d.HeroCorpseScene == corpseScene || d == owner))
			{
				d.HeroCorpseScene = string.Empty;
				d.HeroCorpseMoneyPool = 0;
				d.HeroCorpseMarkerGuid = null;
				if (d == owner && ownerSpool && d.silkMax > 9)
				{
					d.IsSilkSpoolBroken = false;
				}
			}
		}
		// Native CocoonBroken now pays this pool out once and clears the breaker's record.
		breaker.HeroCorpseScene = corpseScene;
		breaker.HeroCorpseMoneyPool = pool;
		breaker.HeroCorpseMarkerGuid = guid;
		if (owner != breaker)
		{
			s.ReportFlow("cocoon", "moved cocoon (" + corpseScene + ", " + pool + " rosaries) to breaker");
		}
	}
}
