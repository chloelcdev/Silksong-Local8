using System;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class AppearanceRootLease : IDisposable
{
	private readonly LocalSession s;

	private readonly GameObject root;

	private readonly ActorMarker marker;

	private readonly PlayerSlot owner;

	private readonly PlayerSlot? previous;

	private readonly ActorHandle handle;

	private readonly ActorHandle applied;

	private readonly bool body;

	private readonly bool bodyVisual;

	private bool disposed;

	internal AppearanceRootLease(LocalSession s, PlayerSlot p, GameObject root)
	{
		this.s = s;
		this.root = root;
		owner = p;
		applied = p.Handle;
		ActorMarker component = root.GetComponent<ActorMarker>();
		marker = (component ? component : root.AddComponent<ActorMarker>());
		previous = marker.Slot;
		handle = marker.Handle;
		body = marker.IsBody;
		bodyVisual = marker.IsBodyVisual;
		marker.Slot = p;
		marker.Handle = p.Handle;
		marker.IsBody = false;
		marker.IsBodyVisual = true;
		try
		{
			s.Appearance.RegisterRoot(p, root);
		}
		catch
		{
			Dispose();
			throw;
		}
	}

	public void Dispose()
	{
		if (disposed)
		{
			return;
		}
		disposed = true;
		if (!marker || marker.Slot != owner || marker.Handle != applied)
		{
			return;
		}
		try
		{
			s.Appearance.DetachRoot(root);
		}
		finally
		{
			try
			{
				if (previous == null)
				{
					s.ForgetTemporaryMarker(marker);
				}
			}
			finally
			{
				marker.Slot = previous;
				marker.Handle = handle;
				marker.IsBody = body;
				marker.IsBodyVisual = bodyVisual;
			}
		}
	}
}
