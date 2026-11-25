using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal class RecoveryLanding
{
	protected readonly LocalSession s;

	private readonly string[] sources = new string[8];

	internal RecoveryLanding(LocalSession s)
	{
		this.s = s;
	}

	internal string Source(PlayerSlot p)
	{
		return sources[p.Index] ?? "none";
	}

	internal bool Try(PlayerSlot p, bool hazard, out Vector3 point)
	{
		sources[p.Index] = "waiting for safe ground";
		if (hazard && Footstep(p, out point))
		{
			sources[p.Index] = "latest verified personal footstep";
			return true;
		}
		if (hazard && NativeHazard(p, out point))
		{
			sources[p.Index] = "native personal hazard marker";
			return true;
		}
		if (!hazard && s.Arenas != null)
		{
			bool? flag = s.Arenas.RevivalLanding(p, out point);
			if (flag.HasValue)
			{
				bool valueOrDefault = flag == true;
				if (valueOrDefault)
				{
					sources[p.Index] = "inside the locked battle";
				}
				return valueOrDefault;
			}
		}
		if (!hazard && Ally(p, out point))
		{
			sources[p.Index] = "knockout companion";
			return true;
		}
		point = p.SafePoint;
		if (p.HasSafePoint && Supported(p, point, hazard))
		{
			sources[p.Index] = "personal safe floor";
			return true;
		}
		if (hazard && ClosestCompanion(p, shareFloor: false, out point))
		{
			sources[p.Index] = "hazard emergency companion";
			return true;
		}
		if (!hazard)
		{
			point = p.Data.hazardRespawnLocation;
			if (Supported(p, point, shareFloor: false))
			{
				sources[p.Index] = "knockout native fallback";
				return true;
			}
		}
		point = default;
		return false;
	}

	private bool Ally(PlayerSlot p, out Vector3 point)
	{
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot != p && Near(playerSlot, p, out point))
			{
				return true;
			}
		}
		point = default;
		return false;
	}

	internal bool Emergency(PlayerSlot p, out Vector3 point)
	{
		if (!ClosestCompanion(p, shareFloor: true, out point))
		{
			return false;
		}
		sources[p.Index] = "timed hazard companion fallback";
		return true;
	}

	private bool ClosestCompanion(PlayerSlot p, bool shareFloor, out Vector3 point)
	{
		ActorPreparation actorPreparation = new ActorPreparation(s, p);
		ActorPreparation actorPreparation2 = default;
		point = default;
		double num = double.PositiveInfinity;
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot == p)
			{
				continue;
			}
			ActorPreparation actorPreparation3 = new ActorPreparation(s, playerSlot);
			bool flag = (shareFloor ? EmergencyNear(playerSlot, p, out var point2) : Near(playerSlot, p, out point2));
			if (!actorPreparation.Current)
			{
				return false;
			}
			if (flag && actorPreparation3.Current)
			{
				double num2 = EmergencyDistance(p, point2);
				if (PartyMath.Finite(num2) && !(num2 >= num))
				{
					num = num2;
					point = point2;
					actorPreparation2 = actorPreparation3;
				}
			}
		}
		return actorPreparation2.Current;
	}

	internal virtual bool EmergencyNear(PlayerSlot ally, PlayerSlot p, out Vector3 point)
	{
		return s.Landing.RescueNear(ally, p, out point);
	}

	internal virtual double EmergencyDistance(PlayerSlot p, Vector3 point)
	{
		return ((Vector2)(point - p.Hero.transform.position)).sqrMagnitude;
	}

	internal virtual bool NativeHazard(PlayerSlot p, out Vector3 point)
	{
		return s.Landing.Hazard(p.Data.hazardRespawnLocation, p, out point);
	}

	internal virtual bool Footstep(PlayerSlot p, out Vector3 point)
	{
		point = default;
		if (s.Checkpoints != null)
		{
			return s.Checkpoints.TrySupported(p, out point);
		}
		return false;
	}

	internal virtual bool Supported(PlayerSlot p, Vector3 point, bool shareFloor)
	{
		return s.Landing.Supported(point, p, shareFloor);
	}

	internal virtual bool Near(PlayerSlot ally, PlayerSlot p, out Vector3 point)
	{
		return s.Landing.Near(ally, p, out point);
	}

	internal static bool Facing(HazardRespawnMarker.FacingDirection facing, float fromX, float toX, bool current)
	{
		return facing switch
		{
			HazardRespawnMarker.FacingDirection.Left => false, 
			HazardRespawnMarker.FacingDirection.Right => true, 
			HazardRespawnMarker.FacingDirection.None => fromX >= toX, 
			_ => current, 
		};
	}
}
