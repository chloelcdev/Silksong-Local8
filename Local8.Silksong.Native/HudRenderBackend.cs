using System.Collections.Generic;

namespace Local8.Silksong.Native;

internal abstract class HudRenderBackend
{
	internal abstract bool Eligible { get; }

	internal abstract bool Target(object camera);

	internal abstract void Collect(List<object> targets);

	internal abstract bool Alive(object target);

	internal abstract bool Hidden(object target);

	internal abstract void Hide(object target, bool hidden);
}
