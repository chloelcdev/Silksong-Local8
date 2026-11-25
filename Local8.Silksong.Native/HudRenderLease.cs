using System;
using System.Collections.Generic;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal sealed class HudRenderLease
{
	private readonly HudRenderBackend backend;

	private readonly List<object> targets = new List<object>(128);

	private readonly List<object> held = new List<object>(128);

	private readonly HashSet<object> unique = new HashSet<object>(ReferenceComparer<object>.Instance);

	private readonly HashSet<object> owned = new HashSet<object>(ReferenceComparer<object>.Instance);

	internal int Count => held.Count;

	internal HudRenderLease(HudRenderBackend backend)
	{
		this.backend = backend;
	}

	internal void BeforeCamera(object camera)
	{
		if (backend.Target(camera))
		{
			BeforeCanvas();
		}
	}

	internal void BeforeCanvas()
	{
		if (!backend.Eligible)
		{
			Restore();
			return;
		}
		targets.Clear();
		unique.Clear();
		backend.Collect(targets);
		for (int i = 0; i < targets.Count; i++)
		{
			object obj = targets[i];
			if (!unique.Add(obj) || !backend.Alive(obj))
			{
				continue;
			}
			if (!owned.Contains(obj))
			{
				if (backend.Hidden(obj))
				{
					continue;
				}
				held.Add(obj);
				owned.Add(obj);
			}
			if (!backend.Hidden(obj))
			{
				backend.Hide(obj, hidden: true);
			}
		}
	}

	internal void Restore()
	{
		List<Exception> list = null;
		for (int num = held.Count - 1; num >= 0; num--)
		{
			object obj = held[num];
			try
			{
				if (backend.Alive(obj) && backend.Hidden(obj))
				{
					backend.Hide(obj, hidden: false);
				}
				owned.Remove(obj);
				held.RemoveAt(num);
			}
			catch (Exception item)
			{
				(list ?? (list = new List<Exception>())).Add(item);
			}
		}
		targets.Clear();
		unique.Clear();
		if (list != null)
		{
			throw new AggregateException("Native HUD rendering restoration", list);
		}
	}
}
