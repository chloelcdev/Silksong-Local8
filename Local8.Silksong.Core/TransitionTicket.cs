using System;

namespace Local8.Silksong.Core;

internal readonly struct TransitionTicket : IEquatable<TransitionTicket>
{
	internal readonly Guid Coordinator;

	internal readonly long Sequence;

	internal TransitionTicket(Guid coordinator, long sequence)
	{
		Coordinator = coordinator;
		Sequence = sequence;
	}

	public bool Equals(TransitionTicket other)
	{
		if (Coordinator == other.Coordinator)
		{
			return Sequence == other.Sequence;
		}
		return false;
	}
}
