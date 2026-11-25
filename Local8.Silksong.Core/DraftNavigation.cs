using System;

namespace Local8.Silksong.Core;

internal sealed class DraftNavigation
{
	private Action? pending;

	internal bool Pending => pending != null;

	internal void Request(bool dirty, Action destination)
	{
		if (dirty)
		{
			pending = destination;
		}
		else
		{
			destination();
		}
	}

	internal void Stay()
	{
		pending = null;
	}

	internal void Resolve(Action prepare)
	{
		if (pending != null)
		{
			prepare();
			Action? action = pending;
			pending = null;
			action?.Invoke();
		}
	}
}
