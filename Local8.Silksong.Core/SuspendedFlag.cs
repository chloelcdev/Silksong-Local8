namespace Local8.Silksong.Core;

internal sealed class SuspendedFlag
{
	private bool desired;

	internal bool Held { get; private set; }

	internal bool Hold(bool current)
	{
		if (!Held)
		{
			desired = current;
		}
		Held = true;
		return false;
	}

	internal bool Release(bool current)
	{
		if (!Held)
		{
			return current;
		}
		Held = false;
		return desired;
	}

	internal bool Set(bool value)
	{
		desired = value;
		return !Held & value;
	}

	internal bool Desired(bool current)
	{
		if (!Held)
		{
			return current;
		}
		return desired;
	}

	internal void Reset()
	{
		Held = false;
		desired = false;
	}
}
