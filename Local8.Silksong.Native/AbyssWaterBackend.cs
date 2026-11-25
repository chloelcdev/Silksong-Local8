using UnityEngine;

namespace Local8.Silksong.Native;

internal abstract class AbyssWaterBackend
{
	internal abstract bool Active(AbyssWater host);

	internal virtual bool SourceActive(SurfaceWaterRegion source)
	{
		return true;
	}

	internal abstract bool Matches(AbyssWater host, GameObject prefab);

	internal abstract AbyssEffectLease Claim(GameObject effect);

	internal virtual HeroController? LegacyHero(Transform target)
	{
		return null;
	}

	internal virtual void Track(AbyssWater host, PartyAbyssWater owner)
	{
	}
}
