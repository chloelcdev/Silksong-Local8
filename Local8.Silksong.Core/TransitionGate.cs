using System;

namespace Local8.Silksong.Core;

internal sealed class TransitionGate
{
	private readonly Guid identity = Guid.NewGuid();

	private readonly ActorHandle[] participants = new ActorHandle[8];

	private long sequence;

	private TransitionTicket active;

	private byte expected;

	private byte arrived;

	internal TransitionPhase Phase { get; private set; }

	internal bool TryBegin(ActorHandle[] actors, out TransitionTicket ticket)
	{
		ticket = default;
		if (actors == null)
		{
			throw new ArgumentNullException("actors");
		}
		if (Phase != TransitionPhase.Idle || actors.Length == 0 || actors.Length > 8)
		{
			return false;
		}
		byte b = 0;
		Guid session = actors[0].Session;
		if (session == Guid.Empty || sequence == long.MaxValue)
		{
			return false;
		}
		for (int i = 0; i < actors.Length; i++)
		{
			ActorHandle actorHandle = actors[i];
			if ((uint)actorHandle.Slot >= 8u || actorHandle.Generation == 0 || actorHandle.Session != session || (b & (1 << actorHandle.Slot)) != 0)
			{
				return false;
			}
			b |= (byte)(1 << actorHandle.Slot);
		}
		for (int j = 0; j < actors.Length; j++)
		{
			participants[actors[j].Slot] = actors[j];
		}
		expected = b;
		arrived = 0;
		active = (ticket = new TransitionTicket(identity, ++sequence));
		Phase = TransitionPhase.Preparing;
		return true;
	}

	internal bool Advance(TransitionTicket ticket, TransitionPhase next)
	{
		if (!Matches(ticket))
		{
			return false;
		}
		if ((Phase == TransitionPhase.Preparing && next == TransitionPhase.Loading) || (Phase == TransitionPhase.Loading && next == TransitionPhase.Arriving))
		{
			Phase = next;
			return true;
		}
		return false;
	}

	internal bool Arrive(TransitionTicket ticket, ActorHandle actor)
	{
		if (!Matches(ticket) || Phase != TransitionPhase.Arriving || !IsParticipant(actor))
		{
			return false;
		}
		byte b = (byte)(1 << actor.Slot);
		if ((arrived & b) != 0)
		{
			return false;
		}
		arrived |= b;
		return true;
	}

	internal bool Depart(TransitionTicket ticket, ActorHandle actor)
	{
		if (!Matches(ticket) || !IsParticipant(actor))
		{
			return false;
		}
		byte b = (byte)(1 << actor.Slot);
		expected &= (byte)(~b);
		arrived &= (byte)(~b);
		participants[actor.Slot] = default;
		return true;
	}

	internal bool TryComplete(TransitionTicket ticket)
	{
		if (!Matches(ticket) || Phase != TransitionPhase.Arriving || arrived != expected)
		{
			return false;
		}
		Clear();
		return true;
	}

	internal bool Cancel(TransitionTicket ticket)
	{
		if (!Matches(ticket))
		{
			return false;
		}
		Clear();
		return true;
	}

	private bool IsParticipant(ActorHandle actor)
	{
		if ((uint)actor.Slot < 8u && (expected & (1 << actor.Slot)) != 0)
		{
			return participants[actor.Slot] == actor;
		}
		return false;
	}

	private bool Matches(TransitionTicket ticket)
	{
		if (Phase != TransitionPhase.Idle)
		{
			return ticket.Equals(active);
		}
		return false;
	}

	private void Clear()
	{
		Phase = TransitionPhase.Idle;
		expected = (arrived = 0);
		active = default;
		Array.Clear(participants, 0, participants.Length);
	}
}
