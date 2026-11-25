using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;

namespace Local8.Silksong.Native;

internal static class PlayerDataPartition
{
	internal static readonly HashSet<string> LocalFields = new HashSet<string>(StringComparer.Ordinal)
	{
		"health", "maxHealth", "healthBlue", "damagedBlue", "damagedPurple", "prevHealth", "silk", "silkParts", "ShellShards", "TempShellShardStore",
		"IsSilkSpoolBroken", "atBench", "hazardRespawnLocation", "hazardRespawnFacing", "isInvincible", "disablePause", "isInventoryOpen", "CurrentCrestID", "PreviousCrestID", "IsCurrentCrestTemp",
		"ToolEquips", "ExtraToolEquips", "Tools", "ToolLiquids", "toolAmountsOverride", "LightningToolToggle", "MaggotCharmHits", "tempRespawnScene", "tempRespawnMarker", "tempRespawnType",
		"nonLethalRespawnScene", "nonLethalRespawnMarker", "nonLethalRespawnType", "HeroCorpseScene", "HeroDeathScenePos", "HeroDeathSceneSize", "HeroCorpseMarkerGuid", "HeroCorpseType", "HeroCorpseMoneyPool", "PreMemoryState",
		"HasStoredMemoryState"
	};

	private static readonly Func<PlayerData, PlayerData> Clone = BuildClone();

	internal static readonly Action<PlayerData, PlayerData> CopyWorld = BuildCopy();

	private static readonly FieldInfo Amounts = FieldAccess.Field(typeof(PlayerData), "toolAmountsOverride");

	internal static void ClearAmounts(PlayerData data)
	{
		Amounts.SetValue(data, null);
	}

	private static Func<PlayerData, PlayerData> BuildClone()
	{
		DynamicMethod dynamicMethod = new DynamicMethod("Local8_PDClone", typeof(PlayerData), new Type[1] { typeof(PlayerData) }, typeof(PlayerDataPartition), skipVisibility: true);
		ILGenerator iLGenerator = dynamicMethod.GetILGenerator();
		iLGenerator.Emit(OpCodes.Ldarg_0);
		iLGenerator.Emit(OpCodes.Call, typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic));
		iLGenerator.Emit(OpCodes.Castclass, typeof(PlayerData));
		iLGenerator.Emit(OpCodes.Ret);
		return (Func<PlayerData, PlayerData>)dynamicMethod.CreateDelegate(typeof(Func<PlayerData, PlayerData>));
	}

	private static Action<PlayerData, PlayerData> BuildCopy()
	{
		DynamicMethod dynamicMethod = new DynamicMethod("Local8_PDWorld", null, new Type[2]
		{
			typeof(PlayerData),
			typeof(PlayerData)
		}, typeof(PlayerDataPartition), skipVisibility: true);
		ILGenerator iLGenerator = dynamicMethod.GetILGenerator();
		FieldInfo[] fields = typeof(PlayerData).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
		foreach (FieldInfo fieldInfo in fields)
		{
			if (!fieldInfo.IsInitOnly && !LocalFields.Contains(fieldInfo.Name))
			{
				iLGenerator.Emit(OpCodes.Ldarg_1);
				iLGenerator.Emit(OpCodes.Ldarg_0);
				iLGenerator.Emit(OpCodes.Ldfld, fieldInfo);
				iLGenerator.Emit(OpCodes.Stfld, fieldInfo);
			}
		}
		iLGenerator.Emit(OpCodes.Ret);
		return (Action<PlayerData, PlayerData>)dynamicMethod.CreateDelegate(typeof(Action<PlayerData, PlayerData>));
	}

	internal static PlayerData Create(PlayerData source)
	{
		PlayerData playerData = Clone(source);
		playerData.ToolEquips = new ToolCrestsData();
		playerData.ExtraToolEquips = new FloatingCrestSlotsData();
		playerData.Tools = new ToolItemsData();
		playerData.ToolLiquids = new ToolItemLiquidsData();
		if (source.ToolEquips != null)
		{
			foreach (KeyValuePair<string, ToolCrestsData.Data> item in source.ToolEquips.Enumerate())
			{
				ToolCrestsData.Data value = item.Value;
				value.Slots = ((value.Slots == null) ? new List<ToolCrestsData.SlotData>() : new List<ToolCrestsData.SlotData>(value.Slots));
				playerData.ToolEquips.SetData(item.Key, value);
			}
		}
		if (source.ExtraToolEquips != null)
		{
			foreach (KeyValuePair<string, ToolCrestsData.SlotData> item2 in source.ExtraToolEquips.Enumerate())
			{
				playerData.ExtraToolEquips.SetData(item2.Key, item2.Value);
			}
		}
		if (source.Tools != null)
		{
			foreach (KeyValuePair<string, ToolItemsData.Data> item3 in source.Tools.Enumerate())
			{
				playerData.Tools.SetData(item3.Key, item3.Value);
			}
		}
		if (source.ToolLiquids != null)
		{
			foreach (KeyValuePair<string, ToolItemLiquidsData.Data> item4 in source.ToolLiquids.Enumerate())
			{
				playerData.ToolLiquids.SetData(item4.Key, item4.Value);
			}
		}
		if (Amounts.GetValue(source) is Dictionary<string, int> dictionary)
		{
			Amounts.SetValue(playerData, new Dictionary<string, int>(dictionary));
		}
		FieldInfo[] fields = typeof(PlayerData).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
		foreach (FieldInfo fieldInfo in fields)
		{
			if (LocalFields.Contains(fieldInfo.Name) && fieldInfo.GetValue(source) is byte[] array)
			{
				fieldInfo.SetValue(playerData, array.Clone());
			}
		}
		playerData.atBench = false;
		playerData.disablePause = false;
		playerData.isInventoryOpen = false;
		return playerData;
	}

	internal static PlayerData RecoverySaveCopy(PlayerData source, int maximum)
	{
		PlayerData playerData = Clone(source);
		maximum = Math.Max(1, maximum);
		playerData.health = ((source.health <= 0) ? maximum : Math.Min(source.health, maximum));
		return playerData;
	}

	internal static void ShareUnlocks(PlayerData world, PlayerData actor)
	{
		foreach (KeyValuePair<string, ToolItemsData.Data> item in world.Tools.Enumerate())
		{
			ToolItemsData.Data data = actor.Tools.GetData(item.Key);
			bool num = !data.IsUnlocked && item.Value.IsUnlocked;
			data.IsUnlocked = item.Value.IsUnlocked;
			data.IsHidden = item.Value.IsHidden;
			if (num)
			{
				data.AmountLeft = item.Value.AmountLeft;
			}
			actor.Tools.SetData(item.Key, data);
		}
		foreach (KeyValuePair<string, ToolCrestsData.Data> item2 in world.ToolEquips.Enumerate())
		{
			ToolCrestsData.Data data2 = actor.ToolEquips.GetData(item2.Key);
			data2.IsUnlocked = item2.Value.IsUnlocked;
			ref List<ToolCrestsData.SlotData> slots = ref data2.Slots;
			if (slots == null)
			{
				slots = new List<ToolCrestsData.SlotData>();
			}
			List<ToolCrestsData.SlotData> slots2 = item2.Value.Slots;
			if (slots2 != null)
			{
				for (int i = 0; i < slots2.Count; i++)
				{
					if (i >= data2.Slots.Count)
					{
						data2.Slots.Add(slots2[i]);
						continue;
					}
					ToolCrestsData.SlotData value = data2.Slots[i];
					value.IsUnlocked = slots2[i].IsUnlocked;
					data2.Slots[i] = value;
				}
			}
			actor.ToolEquips.SetData(item2.Key, data2);
		}
		foreach (KeyValuePair<string, ToolCrestsData.SlotData> item3 in world.ExtraToolEquips.Enumerate())
		{
			ToolCrestsData.SlotData data3 = actor.ExtraToolEquips.GetData(item3.Key);
			data3.IsUnlocked = item3.Value.IsUnlocked;
			actor.ExtraToolEquips.SetData(item3.Key, data3);
		}
	}
}
