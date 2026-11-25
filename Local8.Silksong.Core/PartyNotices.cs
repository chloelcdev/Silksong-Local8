using System;

namespace Local8.Silksong.Core;

internal sealed class PartyNotices
{
	private readonly bool[] requested = new bool[8];

	private readonly bool[] announced = new bool[8];

	private readonly bool[] connected = new bool[8];

	private readonly bool[] pending = new bool[8];

	private readonly PartyNoticeKind[] kinds = new PartyNoticeKind[8];

	private readonly ulong[] order = new ulong[8];

	private ulong sequence;

	private PartyNotice current;

	private bool active;

	private double elapsed;

	internal const double Duration = 3.0;

	internal bool Active => active;

	internal PartyNotice Current => current;

	internal double Opacity
	{
		get
		{
			if (!active)
			{
				return 0.0;
			}
			return Math.Min(1.0, Math.Min(elapsed / 0.15, (3.0 - elapsed) / 0.35));
		}
	}

	internal int Pending
	{
		get
		{
			int num = 0;
			for (int i = 0; i < 8; i++)
			{
				if (pending[i])
				{
					num++;
				}
			}
			return num;
		}
	}

	internal void Observe(int slot, bool occupied, bool ready, bool attached)
	{
		if ((uint)slot >= 8u)
		{
			throw new ArgumentOutOfRangeException("slot");
		}
		if (!occupied)
		{
			if (requested[slot] && announced[slot] && slot != 0)
			{
				Queue(slot, PartyNoticeKind.Left);
			}
			else if (requested[slot] && !announced[slot])
			{
				pending[slot] = false;
			}
			requested[slot] = (announced[slot] = false);
			connected[slot] = attached;
			return;
		}
		if (!requested[slot])
		{
			requested[slot] = true;
			announced[slot] = false;
			connected[slot] = attached;
		}
		if (!announced[slot] & ready)
		{
			announced[slot] = true;
			connected[slot] = attached;
			if (slot != 0)
			{
				Queue(slot, (!attached) ? PartyNoticeKind.Disconnected : PartyNoticeKind.Joined);
			}
		}
		else if (announced[slot] && attached != connected[slot])
		{
			connected[slot] = attached;
			Queue(slot, attached ? PartyNoticeKind.Reconnected : PartyNoticeKind.Disconnected);
		}
	}

	private void Queue(int slot, PartyNoticeKind kind)
	{
		if (active && current.Slot == slot)
		{
			active = false;
			elapsed = 0.0;
		}
		kinds[slot] = kind;
		if (!pending[slot])
		{
			order[slot] = ++sequence;
		}
		pending[slot] = true;
	}

	internal void Advance(double delta, bool visible)
	{
		if (!visible || !PartyMath.Finite(delta) || delta < 0.0)
		{
			return;
		}
		if (active)
		{
			elapsed += Math.Min(0.25, delta);
			if (elapsed >= 3.0)
			{
				active = false;
				elapsed = 0.0;
			}
		}
		if (active)
		{
			return;
		}
		int num = -1;
		ulong num2 = ulong.MaxValue;
		for (int i = 0; i < 8; i++)
		{
			if (pending[i] && order[i] < num2)
			{
				num2 = order[i];
				num = i;
			}
		}
		if (num >= 0)
		{
			current = new PartyNotice(num, kinds[num]);
			pending[num] = false;
			active = true;
			elapsed = 0.0;
		}
	}

	internal void Clear()
	{
		Array.Clear(requested, 0, 8);
		Array.Clear(announced, 0, 8);
		Array.Clear(connected, 0, 8);
		Array.Clear(pending, 0, 8);
		Array.Clear(order, 0, 8);
		active = false;
		current = default;
		elapsed = 0.0;
		sequence = 0uL;
	}

	internal void Dismiss()
	{
		Array.Clear(pending, 0, 8);
		active = false;
		elapsed = 0.0;
	}
}
