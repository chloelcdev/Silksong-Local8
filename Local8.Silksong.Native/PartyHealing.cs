using System;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal sealed class PartyHealing
{
	private sealed class NativeBackend : HealingBackend
	{
		internal override float Distance(PlayerSlot donor, PlayerSlot target)
		{
			return (donor.Hero.transform.position - target.Hero.transform.position).sqrMagnitude;
		}

		internal override void Heal(PlayerSlot target, int masks)
		{
			target.Hero.AddHealth(masks);
		}
	}

	private readonly LocalSession s;

	private readonly HealingBackend backend;

	private bool transferring;

	internal PartyHealing(LocalSession s)
		: this(s, new NativeBackend())
	{
	}

	internal PartyHealing(LocalSession s, HealingBackend backend)
	{
		this.s = s;
		this.backend = backend;
	}

	internal bool Donor(PlayerSlot p)
	{
		if (!transferring && s.IsCurrent(p) && p.Requested && p.Ready && !p.Down && !p.Suspended && !p.WaitingForExit)
		{
			PartyTransports transports = s.Transports;
			if ((transports == null || !transports.Has(p)) && p.Connected && p.Error.Length == 0 && p.Data.health > 0)
			{
				PartyDeath death = s.Death;
				if (death == null)
				{
					return true;
				}
				return !death.Active;
			}
		}
		return false;
	}

	private bool Target(PlayerSlot donor, PlayerSlot p)
	{
		if (p != donor && s.IsCurrent(p) && p.Requested && p.Ready && p.Connected && !p.Suspended && !p.WaitingForExit && p.Error.Length == 0)
		{
			PartyTransports transports = s.Transports;
			if (transports == null || !transports.Has(p))
			{
				if (!p.Down)
				{
					if (!s.Recovery.Manual && p.Data.health > 0)
					{
						return p.Data.health < p.Data.CurrentMaxHealth;
					}
					return false;
				}
				if (s.Recovery.Fatal(p))
				{
					return s.Recovery.DonationRoom(p) > 0;
				}
				return false;
			}
		}
		return false;
	}

	internal PlayerSlot? Select(PlayerSlot donor)
	{
		if (!Donor(donor))
		{
			return null;
		}
		PlayerSlot playerSlot = null;
		bool flag = false;
		float num = float.PositiveInfinity;
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot2 in slots)
		{
			if (Target(donor, playerSlot2))
			{
				float num2 = backend.Distance(donor, playerSlot2);
				if (!float.IsNaN(num2) && !float.IsInfinity(num2) && (playerSlot == null || (playerSlot2.Down && !flag) || (playerSlot2.Down == flag && num2 < num)))
				{
					playerSlot = playerSlot2;
					flag = playerSlot2.Down;
					num = num2;
				}
			}
		}
		return playerSlot;
	}

	internal int Overflow(PlayerSlot donor, int before, int amount)
	{
		if (amount <= 0 || before <= 0 || !Donor(donor))
		{
			return 0;
		}
		int num = (int)Math.Max(0L, (long)amount - (long)Math.Max(0, donor.Data.CurrentMaxHealth - before));
		if (num == 0)
		{
			return 0;
		}
		ActorHandle handle = donor.Handle;
		int num2 = 0;
		transferring = true;
		try
		{
			while (num > 0 && donor.Handle == handle && s.IsCurrent(donor))
			{
				transferring = false;
				PlayerSlot playerSlot = Select(donor);
				transferring = true;
				if (playerSlot == null)
				{
					break;
				}
				int num3 = Math.Min(num, playerSlot.Down ? s.Recovery.DonationRoom(playerSlot) : Math.Max(0, playerSlot.Data.CurrentMaxHealth - Math.Max(0, playerSlot.Data.health)));
				if (num3 == 0)
				{
					break;
				}
				using (s.Context.Enter(playerSlot))
				{
					if (playerSlot.Down)
					{
						if (s.Recovery.Revive(playerSlot, num3))
						{
							goto IL_00fb;
						}
						break;
					}
					backend.Heal(playerSlot, num3);
					goto IL_00fb;
					IL_00fb:
					num -= num3;
					num2 += num3;
					continue;
				}
			}
		}
		finally
		{
			transferring = false;
		}
		return num2;
	}
}
