using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using InControl;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PanelInput : IDisposable
{
	private sealed class Entry
	{
		internal HeroActions? Actions;

		internal bool Waiting;

		internal long Releases;

		internal readonly InputFlagLease<HeroActions> Lease = new InputFlagLease<HeroActions>((HeroActions a) => a.Enabled, (HeroActions a, bool enabled) =>
		{
			if (!enabled && a.Enabled)
			{
				a.ClearInputState();
			}
			a.Enabled = enabled;
		});
	}

	private readonly Entry[] entries = new Entry[8];

	internal int WaitingCount
	{
		get
		{
			int num = 0;
			Entry[] array = entries;
			for (int i = 0; i < array.Length; i++)
			{
				if (array[i].Waiting)
				{
					num++;
				}
			}
			return num;
		}
	}

	internal PanelInput()
	{
		for (int i = 0; i < entries.Length; i++)
		{
			entries[i] = new Entry();
		}
	}

	internal bool Blocked(int index, HeroActions? actions)
	{
		if (entries[index].Waiting)
		{
			return entries[index].Actions == actions;
		}
		return false;
	}

	internal long ReleaseVersion(int index, HeroActions actions)
	{
		if (entries[index].Actions != actions)
		{
			return 0L;
		}
		return entries[index].Releases;
	}

	internal void TickPrimary(bool open)
	{
		GameManager unsafeInstance = GameManager.UnsafeInstance;
		InputHandler inputHandler = (unsafeInstance ? unsafeInstance.inputHandler : null);
		HeroActions heroActions = (inputHandler ? inputHandler.inputActions : null);
		Sync(0, heroActions, heroActions?.Device ?? heroActions?.ActiveDevice ?? InputDevice.Null, open, Application.isFocused);
	}

	internal void Sync(int index, HeroActions? actions, InputDevice device, bool open, bool focused)
	{
		Entry entry = entries[index];
		if (entry.Actions != actions)
		{
			Forget(index);
			entry.Actions = actions;
		}
		if (actions == null)
		{
			return;
		}
		if (open)
		{
			entry.Waiting = true;
			entry.Lease.Hold(actions);
		}
		else if (entry.Waiting)
		{
			if (!focused || HeldButton(actions, device))
			{
				entry.Lease.Hold(actions);
				return;
			}
			actions.ClearInputState();
			entry.Waiting = false;
			entry.Releases++;
			entry.Lease.Release();
		}
	}

	internal static bool HeldButton(HeroActions actions, InputDevice device)
	{
		ReadOnlyCollection<PlayerAction> actions2 = actions.Actions;
		for (int i = 0; i < actions2.Count; i++)
		{
			PlayerAction playerAction = actions2[i];
			if (playerAction != actions.Left && playerAction != actions.Right && playerAction != actions.Up && playerAction != actions.Down && playerAction != actions.RsLeft && playerAction != actions.RsRight && playerAction != actions.RsUp && playerAction != actions.RsDown && LocalControls.Pressed(playerAction, device))
			{
				return true;
			}
		}
		return false;
	}

	internal void Forget(int index)
	{
		Entry entry = entries[index];
		HeroActions actions = entry.Actions;
		entry.Actions = null;
		entry.Waiting = false;
		try
		{
			actions?.ClearInputState();
		}
		finally
		{
			entry.Lease.Release();
		}
	}

	public void Dispose()
	{
		List<Exception> list = null;
		for (int i = 0; i < entries.Length; i++)
		{
			try
			{
				Forget(i);
			}
			catch (Exception item)
			{
				(list ?? (list = new List<Exception>())).Add(item);
			}
		}
		if (list != null)
		{
			throw new AggregateException("Local8 menu input cleanup", list);
		}
	}
}
