using System;
using System.Collections.Generic;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal sealed class SlotRemoval
{
	internal sealed class Ticket : IDisposable
	{
		private SlotRemoval? owner;

		private readonly PlayerSlot player;

		private readonly bool body;

		internal Ticket(SlotRemoval owner, PlayerSlot player, bool body)
		{
			this.owner = owner;
			this.player = player;
			this.body = body;
		}

		public void Dispose()
		{
			SlotRemoval slotRemoval = owner;
			if (slotRemoval != null)
			{
				owner = null;
				slotRemoval.End(player, this, body);
			}
		}
	}

	private readonly Dictionary<PlayerSlot, (Ticket? Leave, Ticket? Body)> active = new Dictionary<PlayerSlot, (Ticket, Ticket)>(ReferenceComparer<PlayerSlot>.Instance);

	internal bool Active(PlayerSlot player)
	{
		return active.ContainsKey(player);
	}

	internal Ticket? BeginLeave(PlayerSlot player)
	{
		return Begin(player, body: false);
	}

	internal Ticket? BeginBody(PlayerSlot player)
	{
		return Begin(player, body: true);
	}

	private Ticket? Begin(PlayerSlot player, bool body)
	{
		active.TryGetValue(player, out (Ticket, Ticket) value);
		if (value.Item2 != null || (!body && value.Item1 != null))
		{
			return null;
		}
		Ticket ticket = new Ticket(this, player, body);
		if (body)
		{
			value.Item2 = ticket;
		}
		else
		{
			value.Item1 = ticket;
		}
		active[player] = value;
		return ticket;
	}

	private void End(PlayerSlot player, Ticket ticket, bool body)
	{
		if (!active.TryGetValue(player, out (Ticket, Ticket) value))
		{
			return;
		}
		if (body)
		{
			if (value.Item2 != ticket)
			{
				return;
			}
			value.Item2 = null;
		}
		else
		{
			if (value.Item1 != ticket)
			{
				return;
			}
			value.Item1 = null;
		}
		if (value.Item1 == null && value.Item2 == null)
		{
			active.Remove(player);
		}
		else
		{
			active[player] = value;
		}
	}
}
