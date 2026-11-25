using System;
using System.Collections.Generic;
using InControl;
using Local8.Silksong.Core;
using Local8.Silksong.Native;
using UnityEngine;

namespace Local8.Silksong.UI;

internal sealed class PartyEquipmentBoard
{
	private readonly LocalSession s;

	private readonly Action back;

	private readonly bool inventory;

	private readonly EquipmentSeat[] seats = new EquipmentSeat[8];

	private readonly List<int> visible = new List<int>(8);

	private InventoryFloatingToolSlots[] layouts = Array.Empty<InventoryFloatingToolSlots>();

	private double nextLayouts;

	private GUIStyle? title;

	private GUIStyle? name;

	private GUIStyle? label;

	private GUIStyle? small;

	private GUIStyle? description;

	private GUIStyle? button;

	private GUIStyle? centered;

	internal bool Active { get; private set; }

	internal PartyEquipmentBoard(LocalSession session, Action back, bool inventory = false)
	{
		s = session;
		this.back = back;
		this.inventory = inventory;
		for (int i = 0; i < seats.Length; i++)
		{
			seats[i] = new EquipmentSeat(inventory);
		}
	}

	internal void Open()
	{
		s.EnsureBound();
		Closed();
		Active = true;
		RefreshLayouts(Time.unscaledTime);
		Refresh(Time.unscaledTime);
		s.Trace?.Record("equipment", inventory ? "inventory board opened" : "F8 board opened");
	}

	internal void Closed()
	{
		bool active = Active;
		Active = false;
		if (active)
		{
			s.Trace?.Record("equipment", inventory ? "inventory board closed" : "F8 board closed");
		}
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			seats[playerSlot.Index].Flush(s, playerSlot);
			seats[playerSlot.Index].Reset();
		}
		visible.Clear();
		layouts = Array.Empty<InventoryFloatingToolSlots>();
		nextLayouts = 0.0;
	}

	internal object Snapshot()
	{
		List<object> list = new List<object>();
		foreach (int item in visible)
		{
			EquipmentSeat equipmentSeat = seats[item];
			list.Add(new
			{
				player = item + 1,
				session = equipmentSeat.Actor.Session,
				generation = equipmentSeat.Actor.Generation,
				view = equipmentSeat.View.ToString(),
				selected = equipmentSeat.Current?.Id,
				Selection = equipmentSeat.Selection,
				First = equipmentSeat.First,
				Details = equipmentSeat.Details,
				Ready = equipmentSeat.Ready,
				CanChange = equipmentSeat.CanChange,
				PendingSave = equipmentSeat.PendingSave,
				Message = equipmentSeat.Message,
				Restriction = equipmentSeat.Restriction
			});
		}
		return new
		{
			active = Active,
			players = list
		};
	}

	private void RefreshLayouts(double now)
	{
		if (!(now < nextLayouts))
		{
			layouts = Resources.FindObjectsOfTypeAll<InventoryFloatingToolSlots>();
			nextLayouts = now + 1.0;
		}
	}

	private void Refresh(double now)
	{
		visible.Clear();
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (!playerSlot.Requested)
			{
				seats[playerSlot.Index].Reset();
				continue;
			}
			visible.Add(playerSlot.Index);
			try
			{
				seats[playerSlot.Index].Refresh(s, playerSlot, now, layouts);
			}
			catch (Exception ex)
			{
				s.ReportFlow("equipment", ex.GetBaseException().Message, playerSlot.Index + 1);
				seats[playerSlot.Index].Message = LocalText.UserError(ex.GetBaseException().Message);
			}
		}
	}

	internal void DisplayChanged()
	{
		EquipmentSeat[] array = seats;
		for (int i = 0; i < array.Length; i++)
		{
			array[i].Input.Reset();
		}
	}

	internal void Tick()
	{
		if (!Active)
		{
			return;
		}
		if (!s.Bound || !(inventory ? s.Inventory.EquipmentVisible : s.PanelOpen) || !s.NativeStateCurrent)
		{
			Closed();
			return;
		}
		double now = Time.unscaledTime;
		RefreshLayouts(now);
		Refresh(now);
		for (int i = 0; i < visible.Count; i++)
		{
			int num = visible[i];
			PlayerSlot playerSlot = s.Slots[num];
			EquipmentSeat equipmentSeat = seats[num];
			try
			{
				InputDevice assigned = EquipmentPanelInput.DeviceFor(s, playerSlot);
				bool allowKeyboard = ((playerSlot.Index != 0) ? (playerSlot.Device == InputDevice.Null) : (playerSlot.Actions?.Device == null || playerSlot.Actions.Device == InputDevice.Null));
				EquipmentCommand equipmentCommand = equipmentSeat.Input.Tick(playerSlot.Ready ? playerSlot.Actions : null, assigned, playerSlot.Handle, allowKeyboard, Application.isFocused, playerSlot.Connected, now, inventory);
				EquipmentCardLayout equipmentCardLayout = new EquipmentCardLayout(EquipmentBoardLayout.Card(i, visible.Count), inventory, equipmentSeat.Rows.Length, equipmentSeat.Picking);
				int capacity = equipmentCardLayout.Capacity;
				// Any player's Inventory/Equipment button closes the shared board (was owner-only), and B at
				// the top level of a card closes it like vanilla B closes the inventory. Previously the only
				// controller exit was the opener pressing their inventory button again; B did nothing.
				if (equipmentCommand.Close || (inventory && equipmentCommand.Cancel && !equipmentSeat.Details && !equipmentSeat.Picking))
				{
					CloseInventory();
					break;
				}
				if (equipmentCommand.Crest)
				{
					equipmentSeat.ShowCrests(s, playerSlot, layouts, now);
					NativeMenuAudio.Play(MenuSound.Submit);
				}
				else if (equipmentCommand.Cancel)
				{
					equipmentSeat.Back();
					equipmentSeat.Refresh(s, playerSlot, now, layouts, force: true);
					NativeMenuAudio.Play(MenuSound.Cancel);
				}
				else if (equipmentCommand.Inspect)
				{
					equipmentSeat.Details = !equipmentSeat.Details;
					equipmentSeat.DetailScroll = 0f;
					NativeMenuAudio.Play(MenuSound.Submit);
				}
				else if (equipmentSeat.Details)
				{
					if (equipmentCommand.Move != 0 || equipmentCommand.Page != 0)
					{
						equipmentSeat.DetailScroll = Math.Max(0f, equipmentSeat.DetailScroll + (float)(equipmentCommand.Move * 45) + (float)(equipmentCommand.Page * 180));
					}
					else if (equipmentCommand.Submit)
					{
						Apply(playerSlot, equipmentSeat);
					}
				}
				else if (equipmentCommand.Move != 0 || equipmentCommand.Page != 0 || equipmentCommand.Across != 0)
				{
					equipmentSeat.Move(equipmentCommand.Move * equipmentCardLayout.Columns + equipmentCommand.Across + equipmentCommand.Page * capacity, capacity);
					NativeMenuAudio.Play(MenuSound.Select);
				}
				else if (equipmentCommand.Submit)
				{
					Apply(playerSlot, equipmentSeat);
				}
			}
			catch (Exception ex)
			{
				s.ReportFlow("equipment", ex.GetBaseException().Message, num + 1);
				equipmentSeat.Message = LocalText.UserError(ex.GetBaseException().Message);
			}
		}
	}

	private void Apply(PlayerSlot p, EquipmentSeat seat)
	{
		try
		{
			seat.Activate(s, p, Time.frameCount, layouts, Time.unscaledTime);
			NativeMenuAudio.Play(MenuSound.Submit);
		}
		catch (Exception ex)
		{
			s.ReportFlow("equipment", ex.GetBaseException().Message, p.Index + 1);
			seat.Message = LocalText.UserError(ex.GetBaseException().Message);
		}
	}

	private void Styles()
	{
		if (title == null)
		{
			title = MenuArt.LabelStyle(32, TextAnchor.MiddleCenter);
		}
		if (name == null)
		{
			name = MenuArt.LabelStyle(23, TextAnchor.MiddleCenter);
		}
		if (label == null)
		{
			label = MenuArt.LabelStyle(18);
		}
		if (small == null)
		{
			small = MenuArt.LabelStyle(14);
		}
		if (centered == null)
		{
			centered = MenuArt.LabelStyle(15, TextAnchor.MiddleCenter);
		}
		if (description == null)
		{
			description = MenuArt.LabelStyle(17);
		}
		if (button == null)
		{
			button = MenuArt.ButtonStyle(GUI.skin.button);
		}
		button.fontSize = 16;
		button.padding = new RectOffset(2, 2, 1, 1);
		button.fixedHeight = 29f;
		Font font = MenuArt.Font;
		GUIStyle? gUIStyle = title;
		GUIStyle? gUIStyle2 = name;
		GUIStyle? gUIStyle3 = label;
		GUIStyle? gUIStyle4 = small;
		GUIStyle? gUIStyle5 = centered;
		GUIStyle? gUIStyle6 = description;
		Font font2 = (button.font = font);
		Font font4 = (gUIStyle6.font = font2);
		Font font6 = (gUIStyle5.font = font4);
		Font font8 = (gUIStyle4.font = font6);
		Font font10 = (gUIStyle3.font = font8);
		Font font12 = (gUIStyle2.font = font10);
		gUIStyle.font = font12;
		GUIStyle? gUIStyle7 = title;
		GUIStyle? gUIStyle8 = name;
		GUIStyle? gUIStyle9 = label;
		GUIStyle? gUIStyle10 = small;
		GUIStyle? gUIStyle11 = centered;
		GUIStyle? gUIStyle12 = description;
		TextClipping textClipping = (button.clipping = TextClipping.Clip);
		TextClipping textClipping3 = (gUIStyle12.clipping = textClipping);
		TextClipping textClipping5 = (gUIStyle11.clipping = textClipping3);
		TextClipping textClipping7 = (gUIStyle10.clipping = textClipping5);
		TextClipping textClipping9 = (gUIStyle9.clipping = textClipping7);
		TextClipping clipping = (gUIStyle8.clipping = textClipping9);
		gUIStyle7.clipping = clipping;
	}

	internal static void Cover()
	{
		if (Event.current.type != EventType.Repaint)
		{
			return;
		}
		Matrix4x4 matrix = GUI.matrix;
		try
		{
			GUI.matrix = Matrix4x4.identity;
			MenuArt.Solid(new Rect(0f, 0f, Screen.width, Screen.height), Color.black);
		}
		finally
		{
			GUI.matrix = matrix;
		}
	}

	internal void Draw()
	{
		if (inventory)
		{
			Cover();
		}
		Matrix4x4 matrix = GUI.matrix;
		GUISkin skin = GUI.skin;
		Color color = GUI.color;
		bool enabled = GUI.enabled;
		PanelNavigation current = PanelNavigation.Current;
		MenuViewport menuViewport = MenuViewport.Fit(Screen.width, Screen.height, 1600.0, 1000.0);
		if (menuViewport.Scale <= 0.0)
		{
			return;
		}
		try
		{
			PanelNavigation.Current = null;
			GUI.skin = MenuArt.Skin;
			Styles();
			GUI.enabled = enabled && Application.isFocused;
			if (GUI.enabled && Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
			{
				Event.current.Use();
				if (inventory)
				{
					CloseInventory();
				}
				else
				{
					Return();
				}
				return;
			}
			if (Event.current.type == EventType.KeyDown || Event.current.type == EventType.KeyUp)
			{
				Event.current.Use();
			}
			GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, Vector3.one * (float)menuViewport.Scale);
			Rect r = new Rect((float)menuViewport.X, (float)menuViewport.Y, 1600f, 1000f);
			EquipmentSilkArt.Window(r);
			GUI.color = EquipmentSilkArt.Ink;
			LocalText.Label(new Rect(r.x + 260f, r.y + 13f, 1080f, 43f), inventory ? "EQUIPO DEL GRUPO" : "EQUIPO", title);
			LocalText.Label(new Rect(r.x + 320f, r.y + 94f, 960f, 20f), LocalText.F("Blasones y herramientas · {0} / {1} jugadores", visible.Count, 8), centered);
			if ((!inventory || !s.Inventory.Direct) && EquipmentSilkArt.Button(new Rect(r.x + 36f, r.y + 36f, 218f, 32f), inventory ? "Pestañas del juego" : "Volver · Esc", button))
			{
				Return();
				return;
			}
			Rect r2 = new Rect(r.xMax - 254f, r.y + 36f, 218f, 32f);
			if (inventory)
			{
				if (EquipmentSilkArt.Button(r2, LocalText.T("Cerrar inventario") + " · Esc", button))
				{
					CloseInventory();
					return;
				}
			}
			else
			{
				int num = 0;
				foreach (int item in visible)
				{
					if (seats[item].Ready)
					{
						num++;
					}
				}
				LocalText.Label(r2, LocalText.F("{0} / {1} preparados", num, visible.Count), centered);
			}
			if (!s.Bound || !s.NativeStateCurrent)
			{
				LocalText.Label(new Rect(r.x + 250f, r.y + 400f, 1100f, 90f), "La partida cambió. Vuelve al menú del grupo para continuar.", name);
			}
			else
			{
				for (int i = 0; i < visible.Count; i++)
				{
					int num2 = visible[i];
					MenuBounds menuBounds = EquipmentBoardLayout.Card(i, visible.Count);
					EquipmentCardLayout layout = new EquipmentCardLayout(new MenuBounds(menuBounds.X + (double)r.x, menuBounds.Y + (double)r.y, menuBounds.Width, menuBounds.Height), inventory, seats[num2].Rows.Length, seats[num2].Picking);
					bool enabled2 = GUI.enabled;
					Color color2 = GUI.color;
					try
					{
						DrawSeat(layout, s.Slots[num2], seats[num2]);
					}
					catch (Exception ex) when (!(ex is ExitGUIException))
					{
						s.ReportFlow("equipment", ex.GetBaseException().Message, num2 + 1);
						seats[num2].Message = LocalText.UserError(ex.GetBaseException().Message);
						LocalText.Label(new Rect((float)layout.Bounds.X + 20f, (float)layout.Bounds.Y + 90f, (float)layout.Bounds.Width - 40f, 100f), seats[num2].Message, small);
					}
					finally
					{
						GUI.enabled = enabled2;
						GUI.color = color2;
					}
				}
			}
			GUI.color = EquipmentSilkArt.Muted;
			LocalText.Label(new Rect(r.x + 120f, r.y + 923f, 1360f, 25f), inventory ? "Each player picks gear with their own controls.   B / Inventory button · Close" : "Cada jugador elige su equipo. En un banco podéis cambiarlo y reponer herramientas.", centered);
			if (!inventory)
			{
				LocalText.Label(new Rect(r.x + 120f, r.y + 954f, 1360f, 25f), "Esprintar · Detalles     Esc · Volver     " + s.Settings.MenuKey.Value.MainKey.ToString() + " · Continuar", centered);
			}
		}
		finally
		{
			PanelNavigation.Current = current;
			GUI.matrix = matrix;
			GUI.skin = skin;
			GUI.color = color;
			GUI.enabled = enabled;
		}
	}

	private void Return()
	{
		NativeMenuAudio.Play(MenuSound.Cancel);
		Closed();
		back();
	}

	private void CloseInventory()
	{
		s.Inventory.RequestClose();
		NativeMenuAudio.Play(MenuSound.Close);
	}

	private static Rect R(MenuBounds b)
	{
		return EquipmentSilkArt.Rect(b);
	}

	private void DrawSeat(EquipmentCardLayout layout, PlayerSlot p, EquipmentSeat seat)
	{
		Rect r = R(layout.Bounds);
		EquipmentSilkArt.Card(r, PlayerSlot.Colors[p.Index], seat.Ready);
		GUI.color = EquipmentSilkArt.Ink;
		MenuArt.LabelFitted(R(layout.Name), s.Settings.Name(p.Index), name, 16);
		GUI.color = EquipmentSilkArt.Muted;
		string text;
		if (p.Connected)
		{
			if (p.Index != 0)
			{
				text = ((p.Device == InputDevice.Null) ? LocalText.T("Teclado") : p.DeviceLabel);
			}
			else
			{
				text = LocalText.T(seat.Input.Controller ? "Mando" : "Teclado y ratón");
			}
		}
		else
		{
			text = LocalText.T("Mando desconectado");
		}
		if (p.Ready && s.IsCurrent(p) && p.Data != null)
		{
			text = text + "   ·   " + LocalText.F("Fragmentos de caparazón {0:N0}", p.Data.ShellShards);
		}
		MenuArt.LabelFitted(R(layout.Device), text, centered, 12, localize: false);
		GUI.color = Color.white;
		if (!p.Ready || !s.IsCurrent(p) || p.Data == null)
		{
			LocalText.Label(new Rect(r.x + 25f, r.y + 95f, r.width - 50f, 110f), (p.Error.Length > 0) ? p.Error : "Esta Hornet se incorporará al continuar.", description);
			return;
		}
		int capacity = layout.Capacity;
		seat.Reveal(capacity);
		EquipmentRow current = seat.Current;
		string text2 = ((!seat.Details) ? (seat.View switch
		{
			EquipmentView.Crests => "Blasones disponibles", 
			EquipmentView.Tools => "Herramientas disponibles", 
			_ => "Equipo puesto", 
		}) : "Efectos");
		string text3 = text2;
		if (seat.Details)
		{
			Rect rect = R(layout.Bounds);
			GUI.color = EquipmentSilkArt.Ink;
			MenuArt.LabelFitted(new Rect(rect.x + 22f, rect.y + 67f, rect.width - 44f, 22f), text3, small, 12);
			DrawDescription(R(layout.Details), current, seat);
			DrawActions(layout, p, seat);
		}
		else
		{
			if (seat.Picking && DrawLoadout(layout, p, seat))
			{
				return;
			}
			GUI.color = EquipmentSilkArt.Muted;
			MenuArt.LabelFitted(R(layout.Section), text3, small, 12);
			LocalText.Label(R(layout.Counter), (seat.Rows.Length == 0) ? "—" : (seat.Selection + 1 + " / " + seat.Rows.Length), centered);
			GUI.color = Color.white;
			bool enabled = GUI.enabled;
			GUI.enabled = enabled && seat.Selection > 0;
			if (EquipmentSilkArt.Arrow(R(layout.Previous), right: false, button))
			{
				seat.Move(-capacity, capacity);
			}
			GUI.enabled = enabled && seat.Selection + 1 < seat.Rows.Length;
			if (EquipmentSilkArt.Arrow(R(layout.Next), right: true, button))
			{
				seat.Move(capacity, capacity);
			}
			GUI.enabled = enabled;
			GUI.color = Color.white;
			if (Event.current.type == EventType.ScrollWheel && R(layout.List).Contains(Event.current.mousePosition))
			{
				seat.Move(Math.Sign(Event.current.delta.y) * 2, capacity);
				Event.current.Use();
			}
			int first = seat.First;
			EquipmentRow[] rows = seat.Rows;
			for (int i = first; i < rows.Length && i < first + capacity; i++)
			{
				EquipmentRow equipmentRow = rows[i];
				Rect r2 = R(layout.Row(i - first));
				bool selected = seat.Selection == i;
				bool flag = EquipmentSilkArt.Row(r2, button, selected, RowTitle(equipmentRow) + " · " + LocalText.EquipmentSubtitle(equipmentRow.Subtitle));
				bool flag2 = inventory && seat.View == EquipmentView.Slots;
				float num = Mathf.Min(r2.width, r2.height - (float)(flag2 ? 13 : 0)) * 0.78f;
				float num2 = r2.center.y - (float)(flag2 ? 6 : 0);
				DrawIcon(inventory ? new Rect(r2.center.x - num * 0.5f, num2 - num * 0.5f, num, num) : new Rect(r2.x + 14f, r2.y + 2f, r2.height - 5f, r2.height - 5f), equipmentRow);
				if (flag2)
				{
					GUI.color = EquipmentSilkArt.Ink;
					string text4 = equipmentRow.Kind switch
					{
						EquipmentRowKind.CrestMenu => LocalText.T("Blasón"), 
						EquipmentRowKind.Extra => LocalText.T("Vestiblasón"), 
						_ => LocalText.F("Ranura {0}", equipmentRow.Index + 1), 
					};
					MenuArt.LabelFitted(new Rect(r2.x + 1f, r2.yMax - 15f, r2.width - 2f, 14f), text4, centered, 9);
					GUI.color = Color.white;
				}
				if (!inventory)
				{
					GUI.color = (equipmentRow.Locked ? EquipmentSilkArt.Muted : EquipmentSilkArt.Ink);
					MenuArt.LabelFitted(new Rect(r2.x + 53f, r2.y + 1f, r2.width - 91f, 31f), RowTitle(equipmentRow), label, 12, localize: false);
					GUI.color = Color.white;
				}
				if (equipmentRow.Equipped)
				{
					EquipmentSilkArt.Glyph(new Rect(r2.xMax - (float)(inventory ? 15 : 32), r2.y + 5f, 10f, 10f), EquipmentGlyph.Ready, EquipmentSilkArt.Alpha(EquipmentSilkArt.Ink, 0.8f));
				}
				if (flag)
				{
					seat.Select(i);
					if (seat.View == EquipmentView.Slots)
					{
						Apply(p, seat);
					}
				}
			}
			current = seat.Current;
			GUI.color = EquipmentSilkArt.Muted;
			string text5;
			if (current == null)
			{
				text5 = LocalText.T("Sin herramientas compatibles");
			}
			else
			{
				text5 = (inventory ? (RowTitle(current) + " · " + LocalText.EquipmentSubtitle(current.Subtitle)) : LocalText.EquipmentSubtitle(current.Subtitle));
			}
			MenuArt.LabelFitted(R(layout.Preview), text5, inventory ? label : small, 12, localize: false);
			GUI.color = Color.white;
			if (layout.Body.Height >= 32.0)
			{
				Rect position = R(layout.Body);
				GUI.BeginGroup(position);
				try
				{
					GUI.Label(new Rect(0f, 0f, position.width, position.height), ((inventory && current != null) ? (LocalText.EquipmentSubtitle(current.Subtitle) + " · ") : "") + ((current == null) ? "" : RowDescription(current)), description);
				}
				finally
				{
					GUI.EndGroup();
				}
			}
			DrawActions(layout, p, seat);
		}
	}

	private bool DrawLoadout(EquipmentCardLayout layout, PlayerSlot player, EquipmentSeat seat)
	{
		Rect r = R(layout.Loadout);
		MenuArt.Solid(r, new Color(0.06f, 0.08f, 0.11f, 0.72f));
		EquipmentSilkArt.Divider(new Rect(r.x, r.yMax - 3f, r.width, 4f));
		EquipmentRow[] loadout = seat.Loadout;
		int targetSlot = seat.TargetSlot;
		EquipmentRow equipmentRow = ((targetSlot >= 0) ? loadout[targetSlot] : null);
		string text = "Equipo puesto";
		if (!layout.Target.Valid && equipmentRow != null)
		{
			text = LocalText.T(text) + "   ·   " + LocalText.EquipmentSubtitle((equipmentRow.Kind == EquipmentRowKind.CrestMenu) ? "Blasón" : equipmentRow.Subtitle);
		}
		GUI.color = EquipmentSilkArt.Muted;
		MenuArt.LabelFitted(R(layout.LoadoutTitle), text, small, 10);
		GUI.color = Color.white;
		if (layout.Target.Valid && equipmentRow != null)
		{
			string source = ((equipmentRow.Kind == EquipmentRowKind.CrestMenu) ? "Blasón" : equipmentRow.Subtitle);
			MenuArt.LabelFitted(R(layout.Target), LocalText.T("Cambiar") + " · " + LocalText.EquipmentSubtitle(source), small, 10);
		}
		int num = Math.Max(0, Math.Min(targetSlot - layout.LoadoutCapacity + 1, loadout.Length - layout.LoadoutCapacity));
		for (int i = num; i < loadout.Length && i < num + layout.LoadoutCapacity; i++)
		{
			EquipmentRow equipmentRow2 = loadout[i];
			Rect r2 = R(layout.LoadoutSlot(i - num));
			bool flag = EquipmentSilkArt.Row(r2, button, i == targetSlot, LocalText.EquipmentSubtitle(equipmentRow2.Subtitle) + " · " + RowTitle(equipmentRow2));
			float num2 = Mathf.Min(r2.width, r2.height) * 0.77f;
			DrawIcon(new Rect(r2.center.x - num2 * 0.5f, r2.center.y - num2 * 0.5f, num2, num2), equipmentRow2);
			if (flag && i != targetSlot && !equipmentRow2.Locked)
			{
				seat.Back();
				seat.Refresh(s, player, Time.unscaledTime, layouts, force: true);
				seat.SelectId(equipmentRow2.Id);
				Apply(player, seat);
				return true;
			}
		}
		return false;
	}

	private void DrawIcon(Rect r, EquipmentRow row)
	{
		Color color = row.Socket switch
		{
			ToolItemType.Red => new Color(0.86f, 0.5f, 0.47f), 
			ToolItemType.Blue => new Color(0.46f, 0.69f, 0.86f), 
			ToolItemType.Yellow => new Color(0.89f, 0.77f, 0.49f), 
			_ => EquipmentSilkArt.Ink, 
		};
		if (row.Socket.HasValue)
		{
			EquipmentSilkArt.Glyph(new Rect(r.x - 2f, r.y - 2f, r.width + 4f, r.height + 4f), EquipmentGlyph.Socket, EquipmentSilkArt.Alpha(color, 0.45f));
		}
		NativeHudArt.Image image = s.HudArt.Request(row.Artwork);
		if (!MenuArt.NativeIcon(r, image, row.Locked ? EquipmentSilkArt.Muted : EquipmentSilkArt.Ink))
		{
			EquipmentGlyph equipmentGlyph;
			switch (row.Kind)
			{
			case EquipmentRowKind.Rest:
				equipmentGlyph = EquipmentGlyph.Bench;
				break;
			case EquipmentRowKind.Ready:
				equipmentGlyph = EquipmentGlyph.Ready;
				break;
			case EquipmentRowKind.CrestMenu:
			case EquipmentRowKind.Crest:
				equipmentGlyph = EquipmentGlyph.Crown;
				break;
			default:
				equipmentGlyph = EquipmentGlyph.Socket;
				break;
			}
			EquipmentGlyph glyph = equipmentGlyph;
			EquipmentSilkArt.Glyph(r, glyph, EquipmentSilkArt.Alpha(color, row.Locked ? 0.3f : 0.8f));
		}
		if (row.Locked)
		{
			EquipmentSilkArt.Glyph(new Rect(r.center.x - 6f, r.center.y - 8f, 12f, 16f), EquipmentGlyph.Lock, EquipmentSilkArt.Ink);
		}
	}

	private void DrawDescription(Rect r, EquipmentRow? row, EquipmentSeat seat)
	{
		if (row != null)
		{
			float num = r.width - 20f;
			string text = RowDescription(row);
			if (row.ToolRemaining >= 0)
			{
				text = text + "\n\n" + LocalText.F("Usos disponibles · {0} / {1}", row.ToolRemaining, row.ToolCapacity);
			}
			if (row.SilkCost > 0)
			{
				text = text + "\n" + LocalText.F("Coste de seda · {0}", row.SilkCost);
			}
			float num2 = Math.Max(r.height, 84f + description.CalcHeight(new GUIContent(text), num));
			seat.DetailScroll = Mathf.Clamp(seat.DetailScroll, 0f, Math.Max(0f, num2 - r.height));
			Vector2 vector = GUI.BeginScrollView(r, new Vector2(0f, seat.DetailScroll), new Rect(0f, 0f, num, num2));
			try
			{
				DrawIcon(new Rect(4f, 3f, 54f, 54f), row);
				GUI.color = EquipmentSilkArt.Ink;
				GUI.Label(new Rect(72f, 0f, num - 76f, 65f), RowTitle(row), label);
				EquipmentSilkArt.Divider(new Rect(0f, 64f, num, 14f));
				GUI.Label(new Rect(0f, 84f, num, num2 - 84f), text, description);
			}
			finally
			{
				GUI.EndScrollView();
			}
			seat.DetailScroll = vector.y;
		}
	}

	private void DrawActions(EquipmentCardLayout layout, PlayerSlot p, EquipmentSeat seat)
	{
		EquipmentRow current = seat.Current;
		GUI.color = EquipmentSilkArt.Muted;
		string text;
		if (seat.Message.Length > 0)
		{
			text = seat.Message;
		}
		else
		{
			text = (seat.CanChange ? "Banco cercano · puedes equiparte." : seat.Restriction);
		}
		LocalText.Label(R(layout.Status), text, small);
		GUI.color = Color.white;
		InputDevice device = (seat.Input.Controller ? EquipmentPanelInput.DeviceFor(s, p) : InputDevice.Null);
		bool enabled = GUI.enabled;
		bool flag = current != null && current.Kind == EquipmentRowKind.Crest && current.Equipped;
		bool flag2 = current != null && !current.Locked && !flag && ((seat.View != EquipmentView.Slots) ? seat.CanChange : (current.Kind != EquipmentRowKind.Rest || (seat.CanChange && s.Benches.CanUse(p))));
		GUI.enabled = enabled & flag2;
		string text2;
		if (flag)
		{
			text2 = "Equipado";
		}
		else
		{
			string text3;
			if (seat.View != EquipmentView.Slots)
			{
				text3 = ((current != null && current.Kind == EquipmentRowKind.Empty) ? "Retirar" : "Equipar");
			}
			else
			{
				string text4;
				switch (current?.Kind)
				{
				case EquipmentRowKind.Rest:
					text4 = "Reponer";
					break;
				case EquipmentRowKind.Ready:
					text4 = (seat.Ready ? "Seguir" : "Preparado");
					break;
				case EquipmentRowKind.CrestMenu:
					text4 = "Cambiar blasón";
					break;
				case EquipmentRowKind.Slot:
				case EquipmentRowKind.Extra:
					text4 = "Cambiar herramienta";
					break;
				default:
					text4 = "Elegir";
					break;
				}
				text3 = text4;
			}
			text2 = text3;
		}
		string text5 = text2;
		if (EquipmentSilkArt.Button(R(layout.Action(0)), text5, button))
		{
			Apply(p, seat);
		}
		GUI.enabled = enabled;
		string text6;
		if (seat.Details)
		{
			text6 = "Ocultar";
		}
		else
		{
			text6 = ((!inventory && p.Actions != null) ? (Hint(p.Actions.Dash) + " · " + LocalText.T("Detalles")) : "Detalles");
		}
		if (EquipmentSilkArt.Button(R(layout.Action(1)), text6, button))
		{
			seat.Details = !seat.Details;
			seat.DetailScroll = 0f;
		}
		if (EquipmentSilkArt.Button(R(layout.Action(2)), (seat.Picking && !seat.Details) ? "Ver ranuras" : "Volver", button))
		{
			seat.Back();
			seat.Refresh(s, p, Time.unscaledTime, layouts, force: true);
		}
		if (inventory && EquipmentSilkArt.Button(R(layout.Action(3)), "Blasón", button))
		{
			seat.ShowCrests(s, p, layouts, Time.unscaledTime);
		}
		if (p.Actions != null)
		{
			GUI.color = EquipmentSilkArt.Muted;
			string text7 = Hint(p.Actions.Jump) + " · " + LocalText.T(seat.Picking ? "Equipar" : "Elegir") + "     " + Hint(p.Actions.Attack) + " · " + LocalText.T("Volver");
			if (inventory)
			{
				text7 = text7 + "     " + Hint(p.Actions.Dash) + " · " + LocalText.T("Cambiar blasón");
			}
			MenuArt.LabelFitted(R(layout.Hint), text7, centered, 11, localize: false);
			GUI.color = Color.white;
		}
		string Hint(PlayerAction action)
		{
			return LocalText.Binding(LocalControls.Hint(action, device));
		}
	}

	private static string RowTitle(EquipmentRow row)
	{
		if (!row.NativeText)
		{
			return LocalText.T(row.Title);
		}
		return row.Title;
	}

	private static string RowDescription(EquipmentRow row)
	{
		if (!row.NativeText)
		{
			return LocalText.T(row.Description);
		}
		return row.Description;
	}
}
