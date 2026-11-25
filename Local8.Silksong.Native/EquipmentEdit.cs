using System;
using System.Collections.Generic;
using System.Linq;

namespace Local8.Silksong.Native;

internal sealed class EquipmentEdit
{
	private readonly PlayerData data;

	private readonly ToolCrestsData crests;

	private readonly FloatingCrestSlotsData extras;

	private readonly string crest;

	private readonly ToolCrestsData.Data before;

	private readonly ToolCrestsData.Data after;

	private readonly bool crestExisted;

	private readonly Dictionary<string, ToolCrestsData.SlotData> extraBefore = new Dictionary<string, ToolCrestsData.SlotData>(StringComparer.Ordinal);

	private readonly Dictionary<string, ToolCrestsData.SlotData> extraAfter = new Dictionary<string, ToolCrestsData.SlotData>(StringComparer.Ordinal);

	private readonly HashSet<string> extraExisted = new HashSet<string>(StringComparer.Ordinal);

	private static readonly FieldAccess.InstanceField<FloatingCrestSlotsData, Dictionary<string, ToolCrestsData.SlotData>> ExtraMap = FieldAccess.Instance<FloatingCrestSlotsData, Dictionary<string, ToolCrestsData.SlotData>>("RuntimeData");

	private static readonly FieldAccess.InstanceField<ToolCrestsData, Dictionary<string, ToolCrestsData.Data>> CrestMap = FieldAccess.Instance<ToolCrestsData, Dictionary<string, ToolCrestsData.Data>>("RuntimeData");

	internal readonly List<string> Tools;

	internal bool Changed { get; private set; }

	private EquipmentEdit(PlayerData owner, string crestId, ToolCrest.SlotInfo[] slots, int index, string? extraId, string tool)
	{
		if (owner.CurrentCrestID != crestId || string.IsNullOrEmpty(crestId))
		{
			throw new InvalidOperationException("El blasón ha cambiado. Vuelve a elegir la ranura.");
		}
		data = owner;
		crests = owner.ToolEquips;
		extras = owner.ExtraToolEquips;
		crest = crestId;
		crestExisted = CrestMap.Get(crests).ContainsKey(crest);
		before = crests.GetData(crest);
		before.Slots = ((before.Slots == null) ? null : new List<ToolCrestsData.SlotData>(before.Slots));
		after = before;
		after.Slots = ((before.Slots == null) ? new List<ToolCrestsData.SlotData>() : new List<ToolCrestsData.SlotData>(before.Slots));
		while (after.Slots.Count < slots.Length)
		{
			after.Slots.Add(default);
		}
		bool flag = extraId != null;
		if (!flag && ((uint)index >= (uint)slots.Length || !SlotUnlocked(slots[index], (index < after.Slots.Count) ? after.Slots[index] : default(ToolCrestsData.SlotData))))
		{
			throw new InvalidOperationException("Ranura bloqueada.");
		}
		if (flag && string.IsNullOrEmpty(extraId))
		{
			throw new InvalidOperationException("Ranura extra no disponible.");
		}
		if (!flag && Required(slots[index]) && tool.Length == 0)
		{
			throw new InvalidOperationException("La habilidad principal del blasón es obligatoria.");
		}
		if (tool.Length > 0)
		{
			for (int i = 0; i < after.Slots.Count; i++)
			{
				if ((flag || i != index) && !(after.Slots[i].EquippedTool != tool))
				{
					if (i < slots.Length && Required(slots[i]) && SlotUnlocked(slots[i], after.Slots[i]))
					{
						throw new InvalidOperationException("Coloca otra habilidad principal antes de mover ésta.");
					}
					ToolCrestsData.SlotData value = after.Slots[i];
					value.EquippedTool = "";
					after.Slots[i] = value;
				}
			}
			foreach (KeyValuePair<string, ToolCrestsData.SlotData> item in extras.Enumerate())
			{
				if (item.Value.EquippedTool == tool && item.Key != extraId)
				{
					ToolCrestsData.SlotData value2 = item.Value;
					value2.EquippedTool = "";
					SetExtra(item.Key, value2);
				}
			}
		}
		if (flag)
		{
			ToolCrestsData.SlotData value3 = extras.GetData(extraId);
			value3.EquippedTool = tool;
			SetExtra(extraId, value3);
		}
		else
		{
			ToolCrestsData.SlotData value4 = after.Slots[index];
			value4.EquippedTool = tool;
			after.Slots[index] = value4;
		}
		Tools = after.Slots.Select((ToolCrestsData.SlotData x) => x.EquippedTool ?? "").ToList();
		Changed = extraAfter.Count > 0 || !Same(before, after);
	}

	internal static bool SlotUnlocked(ToolCrest.SlotInfo slot, ToolCrestsData.SlotData saved)
	{
		if (slot.IsLocked)
		{
			return saved.IsUnlocked;
		}
		return true;
	}

	internal static bool Required(ToolCrest.SlotInfo slot)
	{
		if (slot.Type == ToolItemType.Skill)
		{
			return slot.AttackBinding == AttackToolBinding.Neutral;
		}
		return false;
	}

	internal static EquipmentEdit Slot(PlayerData data, string crest, ToolCrest.SlotInfo[] slots, int index, string tool)
	{
		return new EquipmentEdit(data, crest, slots, index, null, tool ?? "");
	}

	internal static EquipmentEdit Extra(PlayerData data, string crest, ToolCrest.SlotInfo[] slots, string id, string tool)
	{
		return new EquipmentEdit(data, crest, slots, -1, id, tool ?? "");
	}

	private void SetExtra(string id, ToolCrestsData.SlotData value)
	{
		ToolCrestsData.SlotData value2 = extras.GetData(id);
		if (!(value2.EquippedTool == value.EquippedTool))
		{
			extraBefore[id] = value2;
			extraAfter[id] = value;
			if (ExtraMap.Get(extras).ContainsKey(id))
			{
				extraExisted.Add(id);
			}
		}
	}

	internal void Commit(Action<List<string>> refresh)
	{
		if (!Changed)
		{
			return;
		}
		if (this.data.ToolEquips != crests || this.data.ExtraToolEquips != extras || this.data.CurrentCrestID != crest || !Same(crests.GetData(crest), before))
		{
			throw new InvalidOperationException("El equipo ha cambiado. Vuelve a seleccionar la herramienta.");
		}
		foreach (KeyValuePair<string, ToolCrestsData.SlotData> item in extraBefore)
		{
			if (!Same(extras.GetData(item.Key), item.Value))
			{
				throw new InvalidOperationException("Las ranuras extra han cambiado. Vuelve a seleccionar la herramienta.");
			}
		}
		ToolCrestsData.Data data = after;
		data.Slots = new List<ToolCrestsData.SlotData>(after.Slots);
		crests.SetData(crest, data);
		foreach (KeyValuePair<string, ToolCrestsData.SlotData> item2 in extraAfter)
		{
			extras.SetData(item2.Key, item2.Value);
		}
		try
		{
			refresh(Tools);
		}
		catch
		{
			if (this.data.ToolEquips == crests && Same(crests.GetData(crest), after))
			{
				if (crestExisted)
				{
					crests.SetData(crest, before);
				}
				else
				{
					CrestMap.Get(crests).Remove(crest);
				}
			}
			if (this.data.ExtraToolEquips == extras)
			{
				foreach (KeyValuePair<string, ToolCrestsData.SlotData> item3 in extraAfter)
				{
					if (Same(extras.GetData(item3.Key), item3.Value))
					{
						if (extraExisted.Contains(item3.Key))
						{
							extras.SetData(item3.Key, extraBefore[item3.Key]);
						}
						else
						{
							ExtraMap.Get(extras).Remove(item3.Key);
						}
					}
				}
			}
			throw;
		}
	}

	private static bool Same(ToolCrestsData.SlotData a, ToolCrestsData.SlotData b)
	{
		if (a.IsUnlocked == b.IsUnlocked)
		{
			return string.Equals(a.EquippedTool ?? "", b.EquippedTool ?? "", StringComparison.Ordinal);
		}
		return false;
	}

	private static bool Same(ToolCrestsData.Data a, ToolCrestsData.Data b)
	{
		if (a.IsUnlocked != b.IsUnlocked || a.DisplayNewIndicator != b.DisplayNewIndicator || (a.Slots?.Count ?? 0) != (b.Slots?.Count ?? 0))
		{
			return false;
		}
		for (int i = 0; i < (a.Slots?.Count ?? 0); i++)
		{
			if (!Same(a.Slots[i], b.Slots[i]))
			{
				return false;
			}
		}
		return true;
	}
}
