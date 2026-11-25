using System.Collections.Generic;

namespace Local8.Silksong.Native;

internal abstract class ScreenEffectsBackend
{
	internal abstract bool Shared { get; }

	internal abstract IReadOnlyList<object> Renderers { get; }

	internal abstract bool Target(object camera);

	internal abstract bool Alive(object renderer);

	internal abstract bool Enabled(object renderer);

	internal abstract void Enable(object renderer, bool enabled);

	internal virtual void Register(PlayerSlot p)
	{
	}

	internal virtual void Retire(PlayerSlot p)
	{
	}

	internal virtual void Clear()
	{
	}
}
