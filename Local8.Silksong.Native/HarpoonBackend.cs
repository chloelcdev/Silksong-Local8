namespace Local8.Silksong.Native;

internal abstract class HarpoonBackend
{
	internal abstract bool Active(object ring);

	internal virtual bool Engageable(object ring)
	{
		return true;
	}

	internal abstract bool Occupied(object ring);

	internal abstract void Occupied(object ring, bool value);

	internal abstract void Leave(object ring);

	internal abstract void Impact(PlayerSlot p);

	internal virtual void Finished(object ring)
	{
	}

	internal virtual void Reset(object ring)
	{
	}
}
