using System;
using System.Collections.Generic;
using GlobalSettings;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyMaggots
{
	private sealed class Exposure
	{
		internal readonly ActorPreparation Identity;

		internal readonly HashSet<MaggotRegion> Regions = new HashSet<MaggotRegion>(ReferenceComparer<MaggotRegion>.Instance);

		internal bool Draining;

		internal bool OwnedSilkBlock;

		internal float UntilDrain = 0.5f;

		internal Exposure(LocalSession session, PlayerSlot player)
		{
			Identity = new ActorPreparation(session, player);
		}
	}

	private sealed class Cures
	{
		internal readonly ActorPreparation Identity;

		internal readonly HashSet<UnMaggotRegion> Waters = new HashSet<UnMaggotRegion>(ReferenceComparer<UnMaggotRegion>.Instance);

		internal float Elapsed;

		internal Cures(LocalSession session, PlayerSlot player)
		{
			Identity = new ActorPreparation(session, player);
		}
	}

	private const float DrainInterval = 0.5f;

	private readonly LocalSession session;

	private readonly Exposure?[] exposures = new Exposure[8];

	private readonly Cures?[] cures = new Cures[8];

	private readonly List<(UnMaggotRegion Region, Collider2D[] Sensors)> cureAreas = new List<(UnMaggotRegion, Collider2D[])>();

	private float nextCureScan;

	private static readonly FieldAccess.InstanceField<MaggotRegion, SurfaceWaterRegion> Surface = FieldAccess.Instance<MaggotRegion, SurfaceWaterRegion>("surfaceWater");

	private static readonly FieldAccess.InstanceField<UnMaggotRegion, SurfaceWaterRegion> CureSurface = FieldAccess.Instance<UnMaggotRegion, SurfaceWaterRegion>("surfaceWater");

	private static readonly FieldAccess.InstanceField<UnMaggotRegion, MaggotRegion> CureLink = FieldAccess.Instance<UnMaggotRegion, MaggotRegion>("maggotRegion");

	private static readonly Func<MaggotRegion, bool> IsInfestedRegion = FieldAccess.OpenMethod<Func<MaggotRegion, bool>>(typeof(MaggotRegion), "get_IsActive", Array.Empty<Type>());

	private static readonly FieldAccess.InstanceField<UnMaggotRegion, AlertRange> CureAlert = FieldAccess.Instance<UnMaggotRegion, AlertRange>("alertRange");

	private static readonly FieldAccess.InstanceField<HeroController, bool> SilkBlocked = FieldAccess.Instance<HeroController, bool>("isSilkRegenBlocked");

	internal PartyMaggots(LocalSession session)
	{
		this.session = session;
	}

	internal bool Inside(PlayerSlot p)
	{
		Exposure exposure = exposures[p.Index];
		if (exposure != null && exposure.Identity.Current)
		{
			return exposure.Regions.Count > 0;
		}
		return false;
	}

	internal void Contact(MaggotRegion region, PlayerSlot p, bool exit)
	{
		if (exit)
		{
			RemoveRegion(p, region);
		}
		else
		{
			if (!p.Alive || p.Suspended || session.Rescue.IsGhost(p))
			{
				return;
			}
			Exposure exposure = exposures[p.Index];
			if (exposure == null || !exposure.Identity.Current)
			{
				exposure = (exposures[p.Index] = new Exposure(session, p));
			}
			if (!exposure.Regions.Add(region) || exposure.Regions.Count != 1)
			{
				return;
			}
			try
			{
				using (session.Context.Enter(p))
				{
					if (HasShield(p))
					{
						p.Hero.AddToMaggotCharmTimer(Gameplay.MaggotCharmEnterWaterAddTime);
					}
					if (exposure.Identity.Current && !HasShield(p))
					{
						StartDrain(p, exposure);
					}
					if (exposure.Identity.Current)
					{
						EventRegister.SendEvent("MAGGOT CHECK");
					}
				}
			}
			catch (Exception error)
			{
				ReportFailure(p, error);
			}
		}
	}

	private static bool HasShield(PlayerSlot p)
	{
		if (!p.Hero.cState.isMaggoted && p.Data.MaggotCharmHits < 3)
		{
			ToolItem maggotCharm = Gameplay.MaggotCharm;
			if ((object)maggotCharm != null && (bool)maggotCharm)
			{
				return maggotCharm.IsEquipped;
			}
		}
		return false;
	}

	private void StartDrain(PlayerSlot p, Exposure entry)
	{
		entry.Draining = true;
		if (!SilkBlocked.Get(p.Hero))
		{
			entry.OwnedSilkBlock = true;
			p.Hero.SetSilkRegenBlocked(isBlocked: true);
		}
		if (entry.Identity.Current && !p.Hero.cState.isMaggoted)
		{
			p.Hero.SetIsMaggoted(value: true);
		}
		if (entry.Identity.Current && p.Index == 0)
		{
			GameCameras silentInstance = GameCameras.SilentInstance;
			if ((bool)silentInstance && (bool)silentInstance.silkSpool)
			{
				silentInstance.silkSpool.AddUsing(SilkSpool.SilkUsingFlags.Maggot);
			}
			StatusVignette.AddStatus(StatusVignette.StatusTypes.InMaggotRegion);
		}
		session.ReportFlow("maggots", "infestation started", p.Index + 1);
	}

	internal void Tick(float delta)
	{
		if (!session.GameplayAllowed || !PartyMath.Finite(delta) || delta <= 0f)
		{
			return;
		}
		PlayerSlot[] slots = session.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			Exposure exposure = exposures[playerSlot.Index];
			if (!session.IsCurrent(playerSlot) || !playerSlot.Alive)
			{
				Retire(playerSlot);
			}
			else
			{
				if (!playerSlot.Connected || playerSlot.Suspended || playerSlot.WaitingForExit || session.Rescue.IsGhost(playerSlot))
				{
					continue;
				}
				if (exposure == null)
				{
					TickCure(playerSlot, delta);
					continue;
				}
				if (!exposure.Identity.Current)
				{
					Release(playerSlot);
					continue;
				}
				Cures cures = this.cures[playerSlot.Index];
				if (cures != null)
				{
					cures.Elapsed = 0f;
				}
				try
				{
					using (session.Context.Enter(playerSlot))
					{
						if (!exposure.Draining)
						{
							if (HasShield(playerSlot))
							{
								playerSlot.Hero.AddToMaggotCharmTimer(delta);
							}
							if (exposure.Identity.Current && exposures[playerSlot.Index] == exposure && !HasShield(playerSlot))
							{
								StartDrain(playerSlot, exposure);
							}
							continue;
						}
						if (!playerSlot.Hero.cState.isMaggoted)
						{
							playerSlot.Hero.SetIsMaggoted(value: true);
						}
						if (!exposure.Identity.Current || exposures[playerSlot.Index] != exposure)
						{
							continue;
						}
						exposure.UntilDrain -= delta;
						if (!(exposure.UntilDrain > 0f))
						{
							exposure.UntilDrain = 0.5f;
							if (playerSlot.Data.silk > 0)
							{
								playerSlot.Hero.TakeSilk(1);
							}
						}
					}
				}
				catch (Exception error)
				{
					ReportFailure(playerSlot, error);
				}
			}
		}
	}

	private void RemoveRegion(PlayerSlot p, MaggotRegion region)
	{
		Exposure exposure = exposures[p.Index];
		if (exposure != null && exposure.Regions.Remove(region) && exposure.Regions.Count == 0)
		{
			Release(p);
		}
	}

	internal void Disable(MaggotRegion region)
	{
		PlayerSlot[] slots = session.Slots;
		foreach (PlayerSlot p in slots)
		{
			RemoveRegion(p, region);
		}
	}

	internal void DisableSurface(SurfaceWaterRegion surface)
	{
		PlayerSlot[] slots = session.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			Exposure exposure = exposures[playerSlot.Index];
			if (exposure != null && exposure.Regions.RemoveWhere((MaggotRegion region) => !region || (object)Surface.Get(region) == surface) > 0 && exposure.Regions.Count == 0)
			{
				Release(playerSlot);
			}
			Cures cures = this.cures[playerSlot.Index];
			if (cures != null && cures.Waters.RemoveWhere((UnMaggotRegion region) => !region || (object)CureSurface.Get(region) == surface) > 0)
			{
				cures.Elapsed = 0f;
			}
		}
	}

	internal void Release(PlayerSlot p)
	{
		Exposure exposure = exposures[p.Index];
		exposures[p.Index] = null;
		if (exposure == null || !exposure.Identity.Current || !p.Hero)
		{
			return;
		}
		try
		{
			using (session.Context.Enter(p))
			{
				if (exposure.OwnedSilkBlock)
				{
					p.Hero.SetSilkRegenBlocked(isBlocked: false);
				}
				if (exposure.Identity.Current && exposure.Draining && p.Index == 0)
				{
					GameCameras silentInstance = GameCameras.SilentInstance;
					if ((bool)silentInstance && (bool)silentInstance.silkSpool)
					{
						silentInstance.silkSpool.RemoveUsing(SilkSpool.SilkUsingFlags.Maggot);
					}
					StatusVignette.RemoveStatus(StatusVignette.StatusTypes.InMaggotRegion);
				}
				if (exposure.Identity.Current)
				{
					EventRegister.SendEvent("MAGGOT CHECK");
				}
			}
		}
		catch (Exception ex)
		{
			session.ReportFlow("maggots", "cleanup: " + ex.GetBaseException().Message, p.Index + 1);
		}
	}

	private void ReportFailure(PlayerSlot p, Exception error)
	{
		Release(p);
		session.ReportFlow("maggots", "exposure interrupted: " + error.GetBaseException().Message, p.Index + 1);
	}

	internal void CureContact(UnMaggotRegion region, PlayerSlot p, bool exit)
	{
		if ((exit || p.Alive) && (!exit || this.cures[p.Index] != null))
		{
			Cures cures = CureState(p);
			if (!exit)
			{
				cures.Waters.Add(region);
			}
			else if (cures.Waters.Remove(region) && cures.Waters.Count == 0)
			{
				cures.Elapsed = 0f;
			}
		}
	}

	private Cures CureState(PlayerSlot p)
	{
		Cures cures = this.cures[p.Index];
		if (cures == null || !cures.Identity.Current)
		{
			cures = (this.cures[p.Index] = new Cures(session, p));
		}
		return cures;
	}

	private void TickCure(PlayerSlot p, float delta)
	{
		if (!p.Hero.cState.isMaggoted)
		{
			Cures cures = this.cures[p.Index];
			if (cures != null)
			{
				cures.Elapsed = 0f;
			}
			return;
		}
		try
		{
			Cures cures2 = CureState(p);
			cures2.Waters.RemoveWhere((UnMaggotRegion region) => !region || !region.isActiveAndEnabled);
			bool flag = cures2.Waters.Count > 0 || InsideCureArea(p);
			cures2.Elapsed = (flag ? (cures2.Elapsed + delta) : 0f);
			if (cures2.Elapsed < 2f)
			{
				return;
			}
			cures2.Elapsed = 0f;
			using (session.Context.Enter(p))
			{
				p.Hero.SetIsMaggoted(value: false);
				session.ReportFlow("maggots", "cleansed in a cure region", p.Index + 1);
			}
		}
		catch (Exception ex)
		{
			session.ReportFlow("maggots", "cure: " + ex.GetBaseException().Message, p.Index + 1);
		}
	}

	private bool InsideCureArea(PlayerSlot p)
	{
		if (Time.unscaledTime >= nextCureScan)
		{
			nextCureScan = Time.unscaledTime + 2f;
			cureAreas.Clear();
			UnMaggotRegion[] array = UnityEngine.Object.FindObjectsByType<UnMaggotRegion>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
			foreach (UnMaggotRegion unMaggotRegion in array)
			{
				if (!unMaggotRegion || !unMaggotRegion.isActiveAndEnabled || (bool)CureSurface.Get(unMaggotRegion))
				{
					continue;
				}
				MaggotRegion maggotRegion = CureLink.Get(unMaggotRegion);
				if (!maggotRegion || !IsInfestedRegion(maggotRegion))
				{
					AlertRange alertRange = CureAlert.Get(unMaggotRegion);
					if ((bool)alertRange)
					{
						cureAreas.Add((unMaggotRegion, alertRange.GetComponents<Collider2D>()));
					}
				}
			}
		}
		foreach (var cureArea in cureAreas)
		{
			if (!cureArea.Region || !cureArea.Region.isActiveAndEnabled)
			{
				continue;
			}
			Collider2D[] item = cureArea.Sensors;
			foreach (Collider2D collider2D in item)
			{
				if ((bool)collider2D && collider2D.isActiveAndEnabled && collider2D.OverlapPoint(p.Hero.transform.position))
				{
					return true;
				}
			}
		}
		return false;
	}

	internal void Retire(PlayerSlot p)
	{
		cures[p.Index] = null;
		Release(p);
	}

	internal void Clear()
	{
		PlayerSlot[] slots = session.Slots;
		foreach (PlayerSlot p in slots)
		{
			Retire(p);
		}
		cureAreas.Clear();
		nextCureScan = 0f;
	}

	internal void Restore(PlayerSlot p)
	{
		if (!p.InfestationFromPreviousRoom)
		{
			return;
		}
		p.InfestationFromPreviousRoom = false;
		try
		{
			using (session.Context.Enter(p))
			{
				if (!p.Hero.cState.isMaggoted)
				{
					p.Hero.SetIsMaggoted(value: true);
				}
			}
		}
		catch (Exception ex)
		{
			session.ReportFlow("maggots", "restore: " + ex.GetBaseException().Message, p.Index + 1);
		}
	}
}
