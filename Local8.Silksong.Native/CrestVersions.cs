using System;

namespace Local8.Silksong.Native;

internal static class CrestVersions
{
	private static readonly FieldAccess.InstanceField<ToolCrest, ToolCrest> Previous = FieldAccess.Instance<ToolCrest, ToolCrest>("previousVersion");

	private static readonly FieldAccess.InstanceField<ToolCrest, ToolCrest> Upgraded = FieldAccess.Instance<ToolCrest, ToolCrest>("upgradedVersion");

	internal static ToolCrest? Latest(ToolCrest? crest)
	{
		if (!crest || EquipmentRestrictions.Forced(crest.name))
		{
			return crest;
		}
		for (int i = 0; i < 16; i++)
		{
			ToolCrest toolCrest = Upgraded.Get(crest);
			if (!toolCrest || (object)toolCrest == crest || !toolCrest.IsUnlocked || EquipmentRestrictions.Forced(toolCrest.name))
			{
				break;
			}
			crest = toolCrest;
		}
		return crest;
	}

	internal static void Unlocked(LocalSession s, ToolCrest crest)
	{
		ToolCrest toolCrest = Previous.Get(crest);
		if (!toolCrest || !crest.IsUnlocked)
		{
			return;
		}
		string name = toolCrest.name;
		string name2 = crest.name;
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Index == 0 || !playerSlot.Requested || playerSlot.Data == null)
			{
				continue;
			}
			try
			{
				bool flag = playerSlot.Data.CurrentCrestID == name;
				ProfileEquipment.UpgradeCrest(playerSlot.Data, name, name2);
				if (!flag)
				{
					continue;
				}
				if (playerSlot.Ready && !playerSlot.Initializing && s.IsCurrent(playerSlot))
				{
					using (s.Context.Enter(playerSlot))
					{
						ToolItemManager.SetEquippedCrest(name2);
						ToolItemManager.SendEquippedChangedEvent(force: true);
						playerSlot.Hero.CharmUpdate();
					}
				}
				else
				{
					playerSlot.Data.PreviousCrestID = name;
					playerSlot.Data.CurrentCrestID = name2;
				}
			}
			catch (Exception ex)
			{
				s.StoryEquipment.LastError = "Mejora de blasón P" + (playerSlot.Index + 1) + ": " + ex.GetBaseException().Message;
			}
		}
	}
}
