using System;
using System.Collections.Generic;
using System.Linq;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal sealed class EquipmentSeat
{
	internal readonly EquipmentPanelInput Input = new EquipmentPanelInput();

	private readonly bool inventory;

	internal bool Ready;

	internal bool Details;

	internal float DetailScroll;

	internal string Message = "";

	internal string Restriction = "";

	private PlayerData? data;

	private int target = -1;

	private int lastMutationFrame = -1;

	private bool extra;

	private string targetId = "";

	private string crestId = "";

	private string returnId = "";

	private double nextRefresh;

	private ToolCrest? crest;

	private PlayerEquipment.ExtraSlot[] extras = Array.Empty<PlayerEquipment.ExtraSlot>();

	internal EquipmentView View { get; private set; }

	internal int Selection { get; private set; }

	internal int First { get; private set; }

	internal bool PendingSave { get; private set; }

	internal bool CanChange { get; private set; }

	internal EquipmentRow[] Rows { get; private set; } = Array.Empty<EquipmentRow>();

	internal EquipmentRow[] Loadout { get; private set; } = Array.Empty<EquipmentRow>();

	internal bool Picking => View != EquipmentView.Slots;

	internal int TargetSlot
	{
		get
		{
			if (!Picking)
			{
				return -1;
			}
			return Array.FindIndex(Loadout, (EquipmentRow row) => row.Id == returnId);
		}
	}

	internal EquipmentRow? Current
	{
		get
		{
			if (Selection < 0 || Selection >= Rows.Length)
			{
				return null;
			}
			return Rows[Selection];
		}
	}

	internal ActorHandle Actor { get; private set; }

	internal EquipmentSeat(bool inventory = false)
	{
		this.inventory = inventory;
	}

	internal void Reset()
	{
		Input.Reset();
		Actor = default;
		data = null;
		View = EquipmentView.Slots;
		int selection = (First = 0);
		Selection = selection;
		Ready = (Details = (extra = false));
		DetailScroll = 0f;
		EquipmentRow[] rows = (Loadout = Array.Empty<EquipmentRow>());
		Rows = rows;
		Message = (Restriction = (targetId = (crestId = (returnId = ""))));
		bool canChange = (PendingSave = false);
		CanChange = canChange;
		target = -1;
		crest = null;
		extras = Array.Empty<PlayerEquipment.ExtraSlot>();
		nextRefresh = 0.0;
		lastMutationFrame = -1;
	}

	internal void Refresh(LocalSession s, PlayerSlot p, double now, InventoryFloatingToolSlots[] layouts, bool force = false)
	{
		if (Actor != p.Handle || data != p.Data)
		{
			Reset();
			Actor = p.Handle;
			data = p.Data;
			force = true;
		}
		if (!p.Requested || !p.Ready || p.Data == null || !s.IsCurrent(p))
		{
			EquipmentRow[] rows = (Loadout = Array.Empty<EquipmentRow>());
			Rows = rows;
			CanChange = false;
			Ready = false;
			Restriction = ((p.Error.Length > 0) ? p.Error : "Cierra F8 para que esta Hornet se incorpore.");
			return;
		}
		using (s.Context.Enter(p))
		{
			CanChange = PlayerEquipment.CanChange(s, p);
			Restriction = PlayerEquipment.Unavailable(s, p);
			if (!p.Connected)
			{
				Ready = false;
			}
			if (!force && now < nextRefresh && crestId == p.Data.CurrentCrestID)
			{
				return;
			}
			string preferred = Current?.Id ?? ((View == EquipmentView.Slots) ? returnId : "");
			nextRefresh = now + 1.0;
			if (crestId != p.Data.CurrentCrestID)
			{
				View = EquipmentView.Slots;
				Details = false;
				First = 0;
				preferred = "crest";
				Ready = false;
				crestId = p.Data.CurrentCrestID;
			}
			crest = ToolItemManager.GetCrestByName(crestId);
			extras = PlayerEquipment.Extras(layouts);
			if (View == EquipmentView.Tools && (!crest || (extra && !extras.Any((PlayerEquipment.ExtraSlot x) => x.Id == targetId)) || (!extra && (target < 0 || target >= crest.Slots.Length))))
			{
				View = EquipmentView.Slots;
				Details = false;
				preferred = returnId;
			}
			Loadout = BuildLoadout(p);
			List<EquipmentRow> list = new List<EquipmentRow>();
			if (View == EquipmentView.Crests)
			{
				ToolCrest[] array2 = PlayerEquipment.Crests();
				foreach (ToolCrest toolCrest in array2)
				{
					List<EquipmentRow> list2 = list;
					string id = "crest:" + toolCrest.name;
					string title = PlayerEquipment.Name(toolCrest);
					string subtitle;
					if (toolCrest.IsUnlocked)
					{
						subtitle = ((toolCrest.name == crestId) ? "Equipado" : "Blasón");
					}
					else
					{
						subtitle = "Bloqueado";
					}
					list2.Add(new EquipmentRow(id, title, subtitle, toolCrest.Description.ToString(), EquipmentRowKind.Crest, -1, toolCrest, null, !toolCrest.IsUnlocked, toolCrest.name == crestId));
				}
			}
			else if (View == EquipmentView.Tools && (bool)crest)
			{
				ToolItemType kind = (extra ? extras.First((PlayerEquipment.ExtraSlot x) => x.Id == targetId).Type : crest.Slots[target].Type);
				if (extra || !EquipmentEdit.Required(crest.Slots[target]))
				{
					list.Add(new EquipmentRow("empty", "Ranura vacía", "Retirar la herramienta", "Deja libre esta ranura sin cambiar las demás.", EquipmentRowKind.Empty));
				}
				foreach (ToolItem item in from t in PlayerEquipment.Tools()
					where t.Type == kind
					select t)
				{
					string text = Location(p, item.name);
					list.Add(new EquipmentRow("tool:" + item.name, PlayerEquipment.Name(item), (text.Length > 0) ? text : PlayerEquipment.Kind(kind), item.Description.ToString(), EquipmentRowKind.Tool, -1, null, item, locked: false, text.Length > 0, item.Type));
				}
			}
			else
			{
				list.AddRange(Loadout);
				if (!inventory)
				{
					list.Add(new EquipmentRow("rest", "Descansar y reponer", "En el banco", "Recupera vida y repone las herramientas de este jugador con las reglas del juego.", EquipmentRowKind.Rest));
					list.Add(new EquipmentRow("ready", Ready ? "Preparado" : "Marcar como preparado", "Cada jugador decide cuándo termina", "Puedes seguir cambiando tu equipo; el grupo continúa al cerrar F8.", EquipmentRowKind.Ready));
				}
			}
			EquipmentRow[] rows = Loadout;
			for (int num = 0; num < rows.Length; num++)
			{
				rows[num].CapturePresentation(p);
			}
			if (Picking)
			{
				foreach (EquipmentRow item2 in list)
				{
					item2.CapturePresentation(p);
				}
			}
			ReplaceRows(list.ToArray(), preferred);
		}
	}

	private EquipmentRow[] BuildLoadout(PlayerSlot p)
	{
		List<EquipmentRow> list = new List<EquipmentRow>();
		if ((bool)crest)
		{
			list.Add(new EquipmentRow("crest", PlayerEquipment.Name(crest), "Cambiar blasón", crest.Description.ToString(), EquipmentRowKind.CrestMenu, -1, crest));
			List<ToolCrestsData.SlotData> slots = p.Data.ToolEquips.GetData(crestId).Slots;
			for (int i = 0; i < crest.Slots.Length; i++)
			{
				string text = ((slots != null && i < slots.Count) ? (slots[i].EquippedTool ?? "") : "");
				ToolItem toolItem = (string.IsNullOrEmpty(text) ? null : ToolItemManager.GetToolByName(text));
				bool flag = !PlayerEquipment.SlotUnlocked(p, crest, i);
				List<EquipmentRow> list2 = list;
				string text2 = "slot:" + i;
				string text3;
				if ((bool)toolItem)
				{
					text3 = PlayerEquipment.Name(toolItem);
				}
				else
				{
					text3 = (flag ? "Ranura bloqueada" : "Ranura vacía");
				}
				List<EquipmentRow> list3 = list2;
				string id = text2;
				string title = text3;
				string subtitle = SlotLabel(crest, i);
				string description;
				if ((bool)toolItem)
				{
					description = toolItem.Description.ToString();
				}
				else
				{
					description = (flag ? "Desbloquea esta ranura durante la campaña." : "Elige una herramienta de este tipo.");
				}
				list3.Add(new EquipmentRow(id, title, subtitle, description, EquipmentRowKind.Slot, i, null, toolItem, flag, equipped: false, crest.Slots[i].Type));
			}
			for (int j = 0; j < extras.Length; j++)
			{
				PlayerEquipment.ExtraSlot extraSlot = extras[j];
				string equippedTool = p.Data.ExtraToolEquips.GetData(extraSlot.Id).EquippedTool;
				ToolItem toolItem2 = (string.IsNullOrEmpty(equippedTool) ? null : ToolItemManager.GetToolByName(equippedTool));
				list.Add(new EquipmentRow("extra:" + extraSlot.Id, toolItem2 ? PlayerEquipment.Name(toolItem2) : "Ranura vacía", "Vestiblasón · " + PlayerEquipment.Kind(extraSlot.Type), toolItem2 ? toolItem2.Description.ToString() : "Esta herramienta se conserva al cambiar de blasón.", EquipmentRowKind.Extra, j, null, toolItem2, locked: false, equipped: false, extraSlot.Type));
			}
		}
		else
		{
			list.Add(new EquipmentRow("crest", "Elegir blasón", "Blasones de la campaña", "Consulta los blasones disponibles.", EquipmentRowKind.CrestMenu));
		}
		return list.ToArray();
	}

	internal static string SlotLabel(ToolCrest item, int index)
	{
		ToolCrest.SlotInfo slotInfo = item.Slots[index];
		ToolItemType type = slotInfo.Type;
		bool flag = ((type == ToolItemType.Red || type == ToolItemType.Skill) ? true : false);
		string text = ((!flag) ? "" : (slotInfo.AttackBinding switch
		{
			AttackToolBinding.Up => " · arriba", 
			AttackToolBinding.Down => " · abajo", 
			_ => "", 
		}));
		string text2 = text;
		return "Ranura " + (index + 1) + " · " + PlayerEquipment.Kind(slotInfo.Type) + text2;
	}

	private string Location(PlayerSlot p, string id)
	{
		if ((bool)crest)
		{
			List<ToolCrestsData.SlotData> slots = p.Data.ToolEquips.GetData(crestId).Slots;
			int num = 0;
			while (slots != null && num < slots.Count && num < crest.Slots.Length)
			{
				if (slots[num].EquippedTool == id)
				{
					return SlotLabel(crest, num);
				}
				num++;
			}
		}
		PlayerEquipment.ExtraSlot[] array = extras;
		for (int i = 0; i < array.Length; i++)
		{
			PlayerEquipment.ExtraSlot extraSlot = array[i];
			if (p.Data.ExtraToolEquips.GetData(extraSlot.Id).EquippedTool == id)
			{
				return "Vestiblasón · " + PlayerEquipment.Kind(extraSlot.Type);
			}
		}
		return "";
	}

	internal void Select(int index)
	{
		int num = Math.Max(0, Math.Min(Math.Max(0, Rows.Length - 1), index));
		if (num != Selection)
		{
			Selection = num;
			Details = false;
			DetailScroll = 0f;
			Message = "";
		}
	}

	internal void SelectId(string id)
	{
		int num = Array.FindIndex(Rows, (EquipmentRow r) => r.Id == id);
		Select((num >= 0) ? num : Selection);
	}

	internal void ReplaceRows(EquipmentRow[] rows, string preferred)
	{
		string text = Current?.Id ?? "";
		int num = Array.FindIndex(rows, (EquipmentRow r) => r.Id == preferred);
		int selection = ((num >= 0) ? num : Math.Max(0, Math.Min(Math.Max(0, rows.Length - 1), Selection)));
		Rows = rows;
		Selection = selection;
		if (Current?.Id != text)
		{
			Details = false;
			DetailScroll = 0f;
			Message = "";
		}
		First = Math.Min(First, Math.Max(0, Rows.Length - 1));
	}

	internal void Move(int delta, int capacity)
	{
		if (Rows.Length != 0)
		{
			Select(Math.Max(0, Math.Min(Rows.Length - 1, Selection + delta)));
			Reveal(capacity);
		}
	}

	internal void Reveal(int capacity)
	{
		capacity = Math.Max(1, capacity);
		if (Selection < First)
		{
			First = Selection;
		}
		else if (Selection >= First + capacity)
		{
			First = Selection - capacity + 1;
		}
		First = Math.Max(0, Math.Min(Math.Max(0, Rows.Length - capacity), First));
	}

	internal void Back()
	{
		if (Details)
		{
			Details = false;
			DetailScroll = 0f;
		}
		else if (View != EquipmentView.Slots)
		{
			View = EquipmentView.Slots;
			Rows = Array.Empty<EquipmentRow>();
			int selection = (First = 0);
			Selection = selection;
			nextRefresh = 0.0;
		}
		else
		{
			if (!inventory)
			{
				Ready = !Ready;
			}
			nextRefresh = 0.0;
		}
	}

	internal void ShowCrests(LocalSession s, PlayerSlot p, InventoryFloatingToolSlots[] layouts, double now)
	{
		if (p.Ready && s.IsCurrent(p) && p.Connected && Rows.Length != 0)
		{
			if (View == EquipmentView.Crests)
			{
				Back();
				Refresh(s, p, now, layouts, force: true);
				return;
			}
			View = EquipmentView.Crests;
			returnId = "crest";
			Details = false;
			DetailScroll = 0f;
			int selection = (First = 0);
			Selection = selection;
			Rows = Array.Empty<EquipmentRow>();
			Refresh(s, p, now, layouts, force: true);
			SelectId("crest:" + crestId);
		}
	}

	internal void Activate(LocalSession s, PlayerSlot p, int frame, InventoryFloatingToolSlots[] layouts, double now)
	{
		if (Actor != p.Handle || data != p.Data || !p.Ready || !p.Requested || !s.IsCurrent(p))
		{
			return;
		}
		EquipmentRow current = Current;
		if (current == null)
		{
			return;
		}
		if (current.Kind == EquipmentRowKind.Ready)
		{
			Ready = !Ready;
			Refresh(s, p, now, layouts, force: true);
			return;
		}
		if (current.Kind == EquipmentRowKind.CrestMenu)
		{
			ShowCrests(s, p, layouts, now);
			return;
		}
		EquipmentRowKind kind = current.Kind;
		if ((uint)(kind - 1) <= 1u)
		{
			if (current.Locked)
			{
				Message = "Esta ranura está bloqueada por la campaña.";
				return;
			}
			target = current.Index;
			extra = current.Kind == EquipmentRowKind.Extra;
			targetId = ((extra && target < extras.Length) ? extras[target].Id : "");
			returnId = current.Id;
			View = EquipmentView.Tools;
			int selection = (First = 0);
			Selection = selection;
			Rows = Array.Empty<EquipmentRow>();
			Refresh(s, p, now, layouts, force: true);
			if ((bool)current.Tool)
			{
				SelectId("tool:" + current.Tool.name);
			}
		}
		else
		{
			if (lastMutationFrame == frame)
			{
				return;
			}
			ActorHandle handle = p.Handle;
			PlayerData playerData = p.Data;
			using (s.Context.Enter(p))
			{
				if (!PlayerEquipment.CanChange(s, p))
				{
					Message = PlayerEquipment.Unavailable(s, p);
					return;
				}
				if (current.Locked)
				{
					Message = "Este blasón aún no está desbloqueado.";
					return;
				}
				if (View == EquipmentView.Tools && p.Data.CurrentCrestID != crestId)
				{
					Message = "El blasón cambió. Vuelve a elegir la ranura.";
					nextRefresh = 0.0;
					return;
				}
				lastMutationFrame = frame;
				if (current.Kind == EquipmentRowKind.Rest)
				{
					s.Benches.Rest(p, save: false);
				}
				else if (current.Kind == EquipmentRowKind.Crest)
				{
					if (!current.Crest)
					{
						throw new InvalidOperationException("El blasón ya no está disponible.");
					}
					if (current.Crest.name == p.Data.CurrentCrestID)
					{
						Message = "Este blasón ya está equipado.";
						return;
					}
					PlayerEquipment.Crest(s, p, current.Crest);
				}
				else
				{
					kind = current.Kind;
					if ((uint)(kind - 4) <= 1u)
					{
						if (current.Kind == EquipmentRowKind.Tool && !current.Tool)
						{
							throw new InvalidOperationException("La herramienta ya no está disponible.");
						}
						ToolCrest crestByName = ToolItemManager.GetCrestByName(crestId);
						if (!crestByName)
						{
							throw new InvalidOperationException("Blasón no disponible.");
						}
						if (extra)
						{
							PlayerEquipment.ExtraSlot[] array = PlayerEquipment.Extras(layouts);
							int num2 = Array.FindIndex(array, (PlayerEquipment.ExtraSlot e) => e.Id == targetId);
							if (num2 < 0)
							{
								throw new InvalidOperationException("Esta ranura del vestiblasón ya no está disponible.");
							}
							PlayerEquipment.Extra(s, p, array[num2], current.Tool);
						}
						else
						{
							PlayerEquipment.Slot(s, p, crestByName, target, current.Tool);
						}
					}
				}
				if (!(p.Handle != handle) && p.Data == playerData && s.IsCurrent(p))
				{
					Ready = false;
					PendingSave = p.Index != 0 && !s.TrySave(p);
					s.Trace?.Record("equipment", current.Kind.ToString() + " " + current.Id, p.Index + 1);
					View = EquipmentView.Slots;
					Rows = Array.Empty<EquipmentRow>();
					Details = false;
					int selection = (First = 0);
					Selection = selection;
					Refresh(s, p, now, layouts, force: true);
					SelectId(returnId);
					Message = (PendingSave ? "Equipo aplicado; no se pudo guardar el perfil. Se reintentará al cerrar." : "Equipo aplicado.");
				}
			}
		}
	}

	internal void Flush(LocalSession s, PlayerSlot p)
	{
		if (PendingSave && Actor == p.Handle && data == p.Data && s.IsCurrent(p))
		{
			PendingSave = !s.TrySave(p);
		}
	}
}
