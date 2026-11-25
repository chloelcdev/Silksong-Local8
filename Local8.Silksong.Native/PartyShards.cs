using System;
using GlobalSettings;

namespace Local8.Silksong.Native;

internal static class PartyShards
{
	private static int Add(int balance, int amount, int cap)
	{
		return (int)Math.Min(cap, (long)Math.Max(0, balance) + (long)amount);
	}

	internal static void Apply(LocalSession session, PlayerSlot payer, int amount, int cap)
	{
		if (amount < 0)
		{
			payer.Data.ShellShards = (int)Math.Max(0L, (long)payer.Data.ShellShards + (long)amount);
		}
		else
		{
			if (amount == 0)
			{
				return;
			}
			PlayerSlot[] slots = session.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				if (playerSlot != null && playerSlot.Requested && playerSlot.Data != null)
				{
					playerSlot.Data.ShellShards = Add(playerSlot.Data.ShellShards, amount, cap);
					if (playerSlot.Index != 0 && !playerSlot.ProfileLoaded)
					{
						playerSlot.PendingShardPickups = Add(playerSlot.PendingShardPickups, amount, cap);
					}
				}
			}
		}
	}

	internal static void Restore(PlayerSlot player, LocalProfiles.Record record)
	{
		Restore(player, record, (record.ShellShards.HasValue && player.PendingShardPickups > 0) ? Gameplay.GetCurrencyCap(CurrencyType.Shard) : int.MaxValue);
	}

	internal static void Restore(PlayerSlot player, LocalProfiles.Record record, int cap)
	{
		int? shellShards = record.ShellShards;
		if (shellShards.HasValue)
		{
			int valueOrDefault = shellShards.GetValueOrDefault();
			player.Data.ShellShards = Add(valueOrDefault, player.PendingShardPickups, cap);
		}
		shellShards = record.StoredShellShards;
		if (shellShards.HasValue)
		{
			int valueOrDefault2 = shellShards.GetValueOrDefault();
			player.Data.TempShellShardStore = Math.Max(0, valueOrDefault2);
		}
		player.PendingShardPickups = 0;
	}
}
