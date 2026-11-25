using System;

namespace Local8.Silksong.Core;

internal sealed class InputFlagLease<T> where T : class
{
	private readonly Func<T, bool> read;

	private readonly Action<T, bool> write;

	private T? current;

	private bool previous;

	internal InputFlagLease(Func<T, bool> read, Action<T, bool> write)
	{
		this.read = read;
		this.write = write;
	}

	internal void Hold(T? target)
	{
		if (current != target)
		{
			Release();
			if (target != null)
			{
				previous = read(target);
				current = target;
			}
		}
		if (current != null)
		{
			write(current, arg2: false);
		}
	}

	internal void Release()
	{
		T val = current;
		current = null;
		if (val != null)
		{
			write(val, previous);
		}
	}
}
