using System.Collections.Generic;

namespace Local8.Silksong.Native;

internal abstract class BounceBackend
{
	internal virtual bool CanAdvance => true;

	internal abstract List<(BouncePod, HitInstance)> BounceHits { get; }

	internal abstract List<(BouncePod, HitInstance)> InertHits { get; }

	internal abstract BounceGlobals Read();

	internal abstract void Write(BounceGlobals value);

	internal abstract PlayerSlot? Owner(HitInstance hit);

	internal abstract bool Stale(HitInstance hit);

	internal abstract bool Available(BouncePod pod);

	internal abstract bool Alive(object target);

	internal abstract bool Busy(object target);

	internal abstract bool IsPod(object target);

	internal virtual bool MatchesTarget((BouncePod, HitInstance) hit, object target)
	{
		return hit.Item1 == target;
	}

	internal abstract void Process(BouncePod host);

	internal abstract void Cancel(object target);
}
