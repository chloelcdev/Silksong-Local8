using System;
using System.Collections.Generic;

namespace Local8.Silksong.Native;

internal abstract class SwitchBackend
{
	internal abstract bool Alive(object target);

	internal virtual bool Enabled(object target)
	{
		return true;
	}

	internal virtual IEnumerable<(object source, object contact)> Existing(object target)
	{
		return Array.Empty<(object, object)>();
	}

	internal abstract bool ContactAlive(object contact);

	internal abstract PlayerSlot? Owner(object source);

	internal abstract bool Rejected(object source);

	internal abstract object? Player(object target);

	internal abstract void Player(object target, object? source);

	internal abstract void Press(object target, object source);

	internal abstract void Release(object target);

	internal virtual void Disable(object target)
	{
		Release(target);
	}
}
