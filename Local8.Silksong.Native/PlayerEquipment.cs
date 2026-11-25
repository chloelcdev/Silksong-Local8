using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Local8.Silksong.Native;

internal static class PlayerEquipment
{
	internal readonly struct ExtraSlot
	{
		internal readonly string Id;

		internal readonly ToolItemType Type;

		internal ExtraSlot(string id, ToolItemType type)
		{
			Id = id;
			Type = type;
		}
	}

	internal static ToolCrest[] Crests()
	{
		return (from c in ToolItemManager.GetAllCrests()
			where (bool)c && c.IsVisible
			select c).ToArray();
	}

	internal static ToolItem[] Tools()
	{
		return (from t in ToolItemManager.GetUnlockedTools()
			where (bool)t && t.IsUnlockedNotHidden
			select t).ToArray();
	}

	internal static ExtraSlot[] Extras()
	{
		return Extras(Resources.FindObjectsOfTypeAll<InventoryFloatingToolSlots>());
	}

	internal static ExtraSlot[] Extras(InventoryFloatingToolSlots[] layouts)
	{
		Dictionary<string, ExtraSlot> dictionary = new Dictionary<string, ExtraSlot>(StringComparer.Ordinal);
		foreach (InventoryFloatingToolSlots inventoryFloatingToolSlots in layouts)
		{
			if (!inventoryFloatingToolSlots)
			{
				continue;
			}
			object obj = null;
			if (!(FieldAccess.Field(inventoryFloatingToolSlots.GetType(), "configs").GetValue(inventoryFloatingToolSlots) is IEnumerable enumerable))
			{
				continue;
			}
			foreach (object item in enumerable)
			{
				if (item != null && ((PlayerDataTest)FieldAccess.Field(item.GetType(), "Condition").GetValue(item)).IsFulfilled)
				{
					obj = item;
				}
			}
			if (obj == null || !(FieldAccess.Field(obj.GetType(), "Slots").GetValue(obj) is IEnumerable enumerable2))
			{
				continue;
			}
			foreach (object item2 in enumerable2)
			{
				if (item2 != null)
				{
					string text = (string)FieldAccess.Field(item2.GetType(), "Id").GetValue(item2);
					ToolItemType type = (ToolItemType)FieldAccess.Field(item2.GetType(), "Type").GetValue(item2);
					if (!string.IsNullOrEmpty(text))
					{
						dictionary[text] = new ExtraSlot(text, type);
					}
				}
			}
		}
		return dictionary.Values.ToArray();
	}

	internal static string Restriction(PlayerSlot p)
	{
		return EquipmentRestrictions.Reason(p.Data, ToolItemManager.ActiveState, ToolItemManager.IsCursed);
	}

	internal static bool CanChange(LocalSession s, PlayerSlot p)
	{
		if (s.NativeStateCurrent && s.IsCurrent(p) && p.Requested && !p.Initializing && p.Error.Length == 0 && s.RoomReady && p.Alive && p.Connected && !p.Suspended && !p.WaitingForExit && !s.Transports.Has(p) && !s.Rescue.IsGhost(p) && !s.Compatibility.BlocksInput && InventoryPermits(s, p) && !s.Sequences.BlocksInventory && s.Benches.PartyNear())
		{
			return Restriction(p).Length == 0;
		}
		return false;
	}

	private static bool InventoryPermits(LocalSession s, PlayerSlot p)
	{
		if (!s.Inventory.EquipmentOpen)
		{
			if (!s.Inventory.Active && !s.Primary.Data.isInventoryOpen)
			{
				return !p.Data.isInventoryOpen;
			}
			return false;
		}
		return true;
	}

	internal static string Unavailable(LocalSession s, PlayerSlot p)
	{
		if (!s.NativeStateCurrent || !s.IsCurrent(p))
		{
			return "La partida cambió. Vuelve a abrir el equipo de esta sesión.";
		}
		if (!p.Connected)
		{
			return "Mando desconectado. Reasígnalo desde Controles.";
		}
		if (!p.Requested || p.Initializing || p.Error.Length > 0 || !p.Alive || p.Suspended)
		{
			return "Espera a que esta Hornet vuelva a estar disponible.";
		}
		if (!InventoryPermits(s, p))
		{
			return "Cierra el inventario del juego para cambiar el equipo aquí.";
		}
		string text = Restriction(p);
		if (text.Length > 0)
		{
			return text;
		}
		if (s.Sequences.BlocksInventory)
		{
			return "Espera a que termine la secuencia del grupo.";
		}
		if (p.WaitingForExit || s.Transports.Has(p) || s.Rescue.IsGhost(p) || s.Compatibility.BlocksInput)
		{
			return "Termina el viaje, rescate o edición antes de cambiar equipo.";
		}
		if (!s.Benches.PartyNear())
		{
			return "No se está cerca del banco.";
		}
		if (!CanChange(s, p))
		{
			return "Esta Hornet aún no puede equiparse.";
		}
		return "Banco cercano · puedes equiparte.";
	}

	private static void Require(LocalSession s, PlayerSlot p)
	{
		if (!CanChange(s, p))
		{
			throw new InvalidOperationException(Unavailable(s, p));
		}
	}

	internal static void Crest(LocalSession s, PlayerSlot p, ToolCrest crest)
	{
		using (s.Context.Enter(p))
		{
			Require(s, p);
			if (!crest.IsUnlocked || !crest.IsVisible)
			{
				throw new InvalidOperationException("Blasón no disponible.");
			}
			ToolItemManager.SetEquippedCrest(crest.name);
			Changed(p);
		}
	}

	internal static void Slot(LocalSession s, PlayerSlot p, ToolCrest crest, int index, ToolItem? tool)
	{
		using (s.Context.Enter(p))
		{
			Require(s, p);
			p.Data.ToolEquips.GetData(crest.name);
			if (crest.name != p.Data.CurrentCrestID)
			{
				throw new InvalidOperationException("El blasón cambió. Selecciona de nuevo la ranura.");
			}
			if (!crest.IsUnlocked || !SlotUnlocked(p, crest, index))
			{
				throw new InvalidOperationException("Ranura bloqueada.");
			}
			ToolCrest.SlotInfo slotInfo = crest.Slots[index];
			if ((bool)tool && (!tool.IsUnlockedNotHidden || tool.Type != slotInfo.Type))
			{
				throw new InvalidOperationException("Herramienta de otro tipo o bloqueada.");
			}
			Apply(s, p, EquipmentEdit.Slot(p.Data, crest.name, crest.Slots, index, tool ? tool.name : ""));
		}
	}

	internal static void Extra(LocalSession s, PlayerSlot p, ExtraSlot slot, ToolItem? tool)
	{
		using (s.Context.Enter(p))
		{
			Require(s, p);
			if (!Extras().Any((ExtraSlot e) => e.Id == slot.Id && e.Type == slot.Type))
			{
				throw new InvalidOperationException("Ranura extra no disponible.");
			}
			if ((bool)tool && (!tool.IsUnlockedNotHidden || tool.Type != slot.Type))
			{
				throw new InvalidOperationException("Herramienta incompatible.");
			}
			ToolCrest crestByName = ToolItemManager.GetCrestByName(p.Data.CurrentCrestID);
			if (!crestByName)
			{
				throw new InvalidOperationException("Blasón no disponible.");
			}
			Apply(s, p, EquipmentEdit.Extra(p.Data, crestByName.name, crestByName.Slots, slot.Id, tool ? tool.name : ""));
		}
	}

	internal static bool SlotUnlocked(PlayerSlot p, ToolCrest crest, int index)
	{
		if (index < 0 || index >= crest.Slots.Length)
		{
			return false;
		}
		List<ToolCrestsData.SlotData> slots = p.Data.ToolEquips.GetData(crest.name).Slots;
		return EquipmentEdit.SlotUnlocked(crest.Slots[index], (slots != null && index < slots.Count) ? slots[index] : default(ToolCrestsData.SlotData));
	}

	private static void Apply(LocalSession s, PlayerSlot p, EquipmentEdit edit)
	{
		if (!edit.Changed)
		{
			return;
		}
		ToolRuntime toolRuntime = new ToolRuntime();
		toolRuntime.Capture(s.ToolManager);
		try
		{
			edit.Commit((List<string> tools) =>
			{
				ToolRuntime.MarkEquipmentChanged(s.ToolManager);
				ToolItemManager.SetEquippedTools(p.Data.CurrentCrestID, tools);
				Changed(p);
			});
		}
		catch
		{
			if (s.IsCurrent(p))
			{
				toolRuntime.Apply(s.ToolManager);
			}
			throw;
		}
	}

	private static void Changed(PlayerSlot p)
	{
		ToolItemManager.SendEquippedChangedEvent(force: true);
		p.Hero.CharmUpdate();
		p.SilkMaximum = p.Data.CurrentSilkMax;
		p.HealthMaximum = p.Data.CurrentMaxHealth;
	}

	internal static string Name(ToolItem item)
	{
		string text = item.DisplayName.ToString();
		if (!string.IsNullOrWhiteSpace(text))
		{
			return text;
		}
		return item.name;
	}

	internal static string Name(ToolCrest item)
	{
		string text = item.DisplayName.ToString();
		if (!string.IsNullOrWhiteSpace(text))
		{
			return text;
		}
		return item.name;
	}

	internal static string Kind(ToolItemType type)
	{
		return type switch
		{
			ToolItemType.Red => "Roja", 
			ToolItemType.Blue => "Azul", 
			ToolItemType.Yellow => "Amarilla", 
			_ => "Seda", 
		};
	}
}
