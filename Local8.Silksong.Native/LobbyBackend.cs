using System;
using System.Collections.Generic;
using InControl;

namespace Local8.Silksong.Native;

internal abstract class LobbyBackend
{
	internal abstract HeroActions? PrimaryActions { get; }

	internal abstract bool CanBind { get; }

	internal abstract bool CanAdmit { get; }

	internal virtual IReadOnlyList<InputDevice> Devices => Array.Empty<InputDevice>();

	internal virtual bool MayReadStarts => false;

	internal virtual void Warm()
	{
	}

	internal abstract void Bind();

	internal abstract void Join(int index, InputDevice device);
}
