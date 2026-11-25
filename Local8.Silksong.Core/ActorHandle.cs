using System;

namespace Local8.Silksong.Core;

internal readonly struct ActorHandle : IEquatable<ActorHandle>
{
	internal readonly Guid Session;

	internal readonly int Slot;

	internal readonly uint Generation;

	internal ActorHandle(Guid session, int slot, uint generation)
	{
		Session = session;
		Slot = slot;
		Generation = generation;
	}

	public bool Equals(ActorHandle other)
	{
		if (Session == other.Session && Slot == other.Slot)
		{
			return Generation == other.Generation;
		}
		return false;
	}

	public override bool Equals(object? value)
	{
		if (value is ActorHandle other)
		{
			return Equals(other);
		}
		return false;
	}

	public override int GetHashCode()
	{
		return (Session.GetHashCode() * 397) ^ (Slot * 31) ^ (int)Generation;
	}

	public static bool operator ==(ActorHandle a, ActorHandle b)
	{
		return a.Equals(b);
	}

	public static bool operator !=(ActorHandle a, ActorHandle b)
	{
		return !a.Equals(b);
	}
}
