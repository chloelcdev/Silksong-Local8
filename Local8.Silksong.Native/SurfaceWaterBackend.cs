using System.Collections.Generic;
using UnityEngine;

namespace Local8.Silksong.Native;

internal abstract class SurfaceWaterBackend
{
	internal abstract bool Alive(SurfaceWaterRegion region);

	internal abstract int Id(Collider2D collider);

	internal abstract void Enter(SurfaceWaterRegion region, HeroController hero);

	internal abstract void Exit(SurfaceWaterRegion region, HeroController hero);

	internal abstract bool Reenter(SurfaceWaterRegion region, HeroWaterController controller, HeroController hero);

	internal abstract void Membership(SurfaceWaterRegion region, bool inside);

	internal abstract IEnumerable<SurfaceWaterRegion> NativeRegions();

	internal abstract void Disable(PlayerSlot player);
}
