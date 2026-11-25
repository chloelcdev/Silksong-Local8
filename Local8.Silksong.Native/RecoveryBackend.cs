using UnityEngine;

namespace Local8.Silksong.Native;

internal abstract class RecoveryBackend
{
	internal abstract bool Available(PlayerSlot p);

	internal abstract RecoveryBody Prepare(PlayerSlot p);

	internal abstract bool Advancing(PlayerSlot p);

	internal abstract bool Landing(PlayerSlot p, bool hazard, out Vector3 point);

	internal virtual bool BenchLanding(PlayerSlot bench, PlayerSlot actor, out Vector3 point)
	{
		point = default;
		return false;
	}

	internal virtual void Reveal(PlayerSlot p)
	{
	}

	internal virtual bool EmergencyLanding(PlayerSlot p, out Vector3 point)
	{
		point = default;
		return false;
	}

	internal virtual RecoveryBlink? Blink(PlayerSlot p)
	{
		return null;
	}

	internal virtual bool BlinkAllowed(PlayerSlot p)
	{
		return true;
	}

	internal virtual string LandingSource(PlayerSlot p)
	{
		return "backend";
	}

	internal abstract void Restore(PlayerSlot p, Vector3 point, bool hazard);

	internal abstract void LeavingScene(PlayerSlot p, bool hazard);
}
