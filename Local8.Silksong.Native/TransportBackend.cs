using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using UnityEngine;

namespace Local8.Silksong.Native;

internal abstract class TransportBackend
{
	internal abstract bool Active(object host);

	internal abstract bool Available(PlayerSlot p);

	internal abstract TransportBody Capture(PlayerSlot p, bool pilot);

	internal abstract IDisposable Scene(object host, object target, PlayerSlot pilot, object? visual);

	internal virtual IEnumerable<object> MenuReaders(object map)
	{
		return Array.Empty<object>();
	}

	internal virtual PlayerSlot? MenuSource(Fsm? fsm, out bool retired)
	{
		retired = false;
		return null;
	}

	internal virtual Func<bool> MenuReadiness(PlayerSlot player)
	{
		return () => true;
	}

	internal virtual object? MenuPane(object map)
	{
		return null;
	}

	internal virtual bool MenuMapAlive(object map)
	{
		return true;
	}

	internal virtual bool MenuCancelItem(object map, UISelectionListItem item)
	{
		return false;
	}

	internal virtual void CloseMenu(object map)
	{
	}

	internal virtual void DepartBellway(string destination)
	{
	}

	internal virtual void ResetCamera()
	{
	}

	internal virtual void Track(Component host, PartyTransports owner)
	{
	}

	internal virtual double Timeout(object host, object target)
	{
		return 30.0;
	}
}
