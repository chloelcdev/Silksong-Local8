using System;
using UnityEngine.EventSystems;

namespace Local8.Silksong.UI;

internal sealed class TitleMenuInput : IDisposable
{
	private sealed class NativeBackend : TitleInputBackend
	{
		internal override object? Current => EventSystem.current;

		internal override bool Enabled(object target)
		{
			if (target is EventSystem eventSystem && (bool)eventSystem)
			{
				return eventSystem.enabled;
			}
			return false;
		}

		internal override void Set(object target, bool value)
		{
			if (target is EventSystem eventSystem && (bool)eventSystem)
			{
				eventSystem.enabled = value;
			}
		}
	}

	private readonly TitleInputBackend backend;

	private object? held;

	private bool previous;

	private bool waiting;

	private int releaseFrame;

	internal bool Held => held != null;

	internal TitleMenuInput(TitleInputBackend? backend = null)
	{
		this.backend = backend ?? new NativeBackend();
	}

	internal void Tick(bool open, bool title, bool focused, bool neutral, int frame)
	{
		if (!title)
		{
			Dispose();
			return;
		}
		object current = backend.Current;
		if (open)
		{
			if (current != null && current != held)
			{
				Dispose();
				held = current;
				previous = backend.Enabled(current);
			}
			if (held != null)
			{
				backend.Set(held, value: false);
			}
			waiting = true;
			releaseFrame = frame + 1;
		}
		else
		{
			if (!waiting)
			{
				return;
			}
			if (!focused || !neutral || frame <= releaseFrame)
			{
				if (held != null)
				{
					backend.Set(held, value: false);
				}
			}
			else
			{
				Dispose();
			}
		}
	}

	public void Dispose()
	{
		object obj = held;
		held = null;
		waiting = false;
		if (obj != null)
		{
			backend.Set(obj, previous);
		}
	}
}
