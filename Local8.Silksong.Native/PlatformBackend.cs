namespace Local8.Silksong.Native;

internal abstract class PlatformBackend
{
	internal abstract bool Active(object platform);

	internal abstract bool Moving(object platform);

	internal abstract bool HasTracker(object platform);

	internal abstract bool Inside(object platform, PlayerSlot p);

	internal abstract bool Forced(object platform, PlayerSlot p);

	internal abstract bool Grounded(PlayerSlot p);

	internal virtual bool LegacyInside(object platform, PlayerSlot p)
	{
		return false;
	}

	internal abstract object? Target(object platform);

	internal abstract object? Parent(PlayerSlot p);

	internal abstract void Parent(PlayerSlot p, object? parent);

	internal abstract int Interpolation(PlayerSlot p);

	internal abstract void Interpolation(PlayerSlot p, int value);

	internal abstract bool BodyAlive(PlayerSlot p);

	internal abstract object? BodyCollider(PlayerSlot p);

	internal abstract object? Others(object split);

	internal abstract bool ColliderAlive(object collider);

	internal virtual bool ColliderExists(object collider)
	{
		return true;
	}

	internal abstract bool Ignored(object body, object platform);

	internal abstract void Ignore(object body, object platform, bool value);

	internal virtual void Scan(PartyPlatforms owner)
	{
	}
}
