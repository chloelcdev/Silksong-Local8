using System;
using System.Collections.Generic;
using System.Linq;

namespace Local8.Silksong.Native;

internal static class ProfileEquipment
{
	internal static bool ForcedResources(string saved, string current)
	{
		if (!string.IsNullOrEmpty(saved))
		{
			return string.Equals(saved, current, StringComparison.Ordinal);
		}
		return false;
	}

	internal static bool RestoreVersion(string source, string target, ToolCrestsData saved)
	{
		if (source == target)
		{
			return true;
		}
		return !saved.Enumerate().Any((KeyValuePair<string, ToolCrestsData.Data> other) => other.Key == target && other.Value.IsUnlocked && other.Value.Slots != null);
	}

	internal static bool UpgradeCrest(PlayerData data, string source, string target)
	{
		if (source == target)
		{
			return false;
		}
		ToolCrestsData.Data data2 = data.ToolEquips.GetData(target);
		if (data2.IsUnlocked)
		{
			return false;
		}
		ToolCrestsData.Data data3 = data.ToolEquips.GetData(source);
		data2.IsUnlocked = true;
		data2.DisplayNewIndicator = true;
		data2.Slots = ((data3.Slots == null) ? new List<ToolCrestsData.SlotData>() : new List<ToolCrestsData.SlotData>(data3.Slots));
		data.ToolEquips.SetData(target, data2);
		return true;
	}

	internal static int RestoreHealth(int saved, int maximum)
	{
		maximum = Math.Max(1, maximum);
		if (saved > 0)
		{
			return Math.Min(saved, maximum);
		}
		return maximum;
	}

	internal static List<string> RestoreSlots(ToolCrest.SlotInfo[] slots, ToolCrestsData.Data current, ToolCrestsData.Data saved, Func<string, ToolItemType, bool> valid)
	{
		int num = Math.Max(slots.Length, current.Slots?.Count ?? 0);
		List<string> list = new List<string>(num);
		for (int i = 0; i < num; i++)
		{
			list.Add((current.Slots != null && i < current.Slots.Count) ? (current.Slots[i].EquippedTool ?? "") : "");
		}
		for (int j = 0; j < slots.Length && j < (saved.Slots?.Count ?? 0); j++)
		{
			ToolCrestsData.SlotData saved2 = ((current.Slots != null && j < current.Slots.Count) ? current.Slots[j] : default(ToolCrestsData.SlotData));
			if (!EquipmentEdit.SlotUnlocked(slots[j], saved2))
			{
				continue;
			}
			string text = saved.Slots[j].EquippedTool ?? "";
			if (text.Length > 0)
			{
				if (valid(text, slots[j].Type))
				{
					list[j] = text;
				}
			}
			else if (!EquipmentEdit.Required(slots[j]))
			{
				list[j] = "";
			}
		}
		HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
		for (int k = 0; k < 2; k++)
		{
			for (int l = 0; l < slots.Length; l++)
			{
				if (EquipmentEdit.Required(slots[l]) == (k == 0) && list[l].Length != 0 && !hashSet.Add(list[l]))
				{
					list[l] = "";
				}
			}
		}
		return list;
	}

	internal static void RestoreExtras(FloatingCrestSlotsData target, FloatingCrestSlotsData saved, PlayerEquipment.ExtraSlot[] available, Func<string, ToolItemType, bool> valid)
	{
		Dictionary<string, ToolCrestsData.SlotData> dictionary = saved.Enumerate().ToDictionary((KeyValuePair<string, ToolCrestsData.SlotData> p) => p.Key, (KeyValuePair<string, ToolCrestsData.SlotData> p) => p.Value, StringComparer.Ordinal);
		for (int num = 0; num < available.Length; num++)
		{
			PlayerEquipment.ExtraSlot extraSlot = available[num];
			if (dictionary.TryGetValue(extraSlot.Id, out var value))
			{
				string text = value.EquippedTool ?? "";
				if (text.Length <= 0 || valid(text, extraSlot.Type))
				{
					ToolCrestsData.SlotData data = target.GetData(extraSlot.Id);
					data.EquippedTool = text;
					target.SetData(extraSlot.Id, data);
				}
			}
		}
		HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
		KeyValuePair<string, ToolCrestsData.SlotData>[] array = target.Enumerate().OrderBy((KeyValuePair<string, ToolCrestsData.SlotData> p) => p.Key, StringComparer.Ordinal).ToArray();
		for (int num = 0; num < array.Length; num++)
		{
			KeyValuePair<string, ToolCrestsData.SlotData> keyValuePair = array[num];
			string text2 = keyValuePair.Value.EquippedTool ?? "";
			if (text2.Length != 0 && !hashSet.Add(text2))
			{
				ToolCrestsData.SlotData value2 = keyValuePair.Value;
				value2.EquippedTool = "";
				target.SetData(keyValuePair.Key, value2);
			}
		}
	}
}
