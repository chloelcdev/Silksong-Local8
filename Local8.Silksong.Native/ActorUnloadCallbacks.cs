using System;
using System.Collections.Generic;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal sealed class ActorUnloadCallbacks
{
	private sealed class Entry
	{
		internal PlayerSlot Owner;

		internal ActorHandle Handle;

		internal Action Original;

		internal Action Wrapped;

		internal bool Active = true;

		internal bool Executing;
	}

	private readonly LocalSession s;

	private readonly List<Entry> entries = new List<Entry>();

	private bool flushing;

	internal int Count => entries.Count;

	internal ActorUnloadCallbacks(LocalSession session)
	{
		s = session;
	}

	internal Action Add(PlayerSlot? owner, Action callback, bool targeting)
	{
		if (((owner == null || owner.Index == 0) | targeting) || !s.IsCurrent(owner))
		{
			return callback;
		}
		Entry entry = new Entry
		{
			Owner = owner,
			Handle = owner.Handle,
			Original = callback
		};
		entry.Wrapped = () =>
		{
			Invoke(entry);
		};
		entries.Add(entry);
		return entry.Wrapped;
	}

	internal Action Remove(PlayerSlot? owner, Action callback)
	{
		for (int num = entries.Count - 1; num >= 0; num--)
		{
			Entry entry = entries[num];
			if (entry.Active && !(entry.Original != callback) && (owner == null || (entry.Owner == owner && !(entry.Handle != owner.Handle))))
			{
				entry.Active = false;
				entries.RemoveAt(num);
				return entry.Wrapped;
			}
		}
		return callback;
	}

	private void Invoke(Entry entry)
	{
		if (!entry.Active || entry.Executing)
		{
			return;
		}
		if (entry.Owner.Handle != entry.Handle || !s.IsCurrent(entry.Owner))
		{
			Forget(entry);
			return;
		}
		entry.Executing = true;
		try
		{
			using (s.Context.Enter(entry.Owner))
			{
				entry.Original();
			}
		}
		finally
		{
			entry.Executing = false;
		}
	}

	internal void Flush()
	{
		if (flushing)
		{
			return;
		}
		flushing = true;
		try
		{
			List<Exception> list = new List<Exception>();
			Entry[] array = entries.ToArray();
			foreach (Entry entry in array)
			{
				try
				{
					Invoke(entry);
				}
				catch (Exception item)
				{
					list.Add(item);
				}
			}
			if (list.Count > 0)
			{
				throw new AggregateException("Actor unloading callbacks", list);
			}
		}
		finally
		{
			flushing = false;
		}
	}

	private void Forget(Entry e)
	{
		e.Active = false;
		entries.Remove(e);
		s.Manager.UnloadingLevel -= e.Wrapped;
	}

	internal void Retire(PlayerSlot p)
	{
		Entry[] array = entries.ToArray();
		foreach (Entry entry in array)
		{
			if (entry.Owner == p)
			{
				Forget(entry);
			}
		}
	}

	internal void Clear()
	{
		Entry[] array = entries.ToArray();
		foreach (Entry e in array)
		{
			Forget(e);
		}
	}
}
