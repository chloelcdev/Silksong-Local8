using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using BepInEx.Configuration;
using InControl;
using Local8.Silksong.Core;
using Local8.Silksong.Native;
using UnityEngine;

namespace Local8.Silksong.UI;

internal sealed class PartyPanel : IDisposable
{
	private bool editCloth = true;

	private int hexFor = -1;

	private bool hexCloth;

	private string hex = "";

	private string hexError = "";

	private ToolItem? inspectedTool;

	private ToolCrest? inspectedCrest;

	private ActorHandle equipmentActor;

	private string equipmentCrest = "";

	private string equipmentQuery = "";

	private string equipmentReturnId = "";

	private string descriptionRaw = "";

	private string descriptionPlain = "";

	private Vector2 equipmentScroll;

	private int equipmentPage;

	private ToolItem[] filteredTools = Array.Empty<ToolItem>();

	private ToolItem[]? filteredSource;

	private string filteredQuery = "";

	private ToolItemType filteredKind;

	private static readonly string[] DifficultyNames = new string[4] { "Fácil", "Normal", "Difícil", "Experto" };

	private readonly LocalSession s;

	private readonly Action close;

	private readonly Action capture;

	private readonly Action folder;

	private readonly Func<string> diagnostic;

	private readonly Action<bool>? nativeControls;

	private GUIStyle? title;

	private GUIStyle? text;

	private GUIStyle? muted;

	private GUIStyle? subtitle;

	private GUIStyle? button;

	private GUIStyle? small;

	private GUIStyle? icon;

	private GUIStyle? slotName;

	private GUIStyle? slotState;

	private int selected = 1;

	private int tab;

	private int interfacePage;

	private Vector2 scroll;

	private ToolCrest[] crests = Array.Empty<ToolCrest>();

	private ToolItem[] tools = Array.Empty<ToolItem>();

	private PlayerEquipment.ExtraSlot[] extras = Array.Empty<PlayerEquipment.ExtraSlot>();

	private int choice = -1;

	private bool extraChoice;

	private bool controllerMode;

	private BindingEditor? editor;

	private string nickname = "";

	private int nicknameFor = -1;

	private const int RemotePlayTab = 8;

	private static readonly string[] Tabs = new string[9] { "Resumen", "Controles", "Equipo", "Cámara", "Interfaz", "Ajustes", "Informes", "Aspecto", "Jugar a distancia" };

	private static readonly string[] ColorNames = new string[8] { "Marfil", "Azul", "Rosa", "Verde", "Violeta", "Dorado", "Turquesa", "Ámbar" };

	private static readonly int[] ControlOrder = new int[18]
	{
		2, 3, 4, 5, 6, 7, 0, 1, 9, 10,
		8, 11, 12, 13, 14, 15, 16, 17
	};

	private readonly DraftNavigation navigation = new DraftNavigation();

	private readonly PanelNavigation nav = new PanelNavigation();

	private readonly PartyHud hud;

	private string draftError = "";

	private readonly PartyEquipmentBoard equipmentBoard;

	private int remotePlayReturnTab;

	private string remotePlayStatus = "";

	private int reconnectSeat = -1;

	private float reconnectUntil;

	private readonly HashSet<InputDevice> releasedPads = new HashSet<InputDevice>();

	private static readonly string[] InterfaceNames = new string[3] { "HUD", "Jugadores", "Avisos y sonido" };

	private bool InspectingEquipment
	{
		get
		{
			if ((object)inspectedTool == null)
			{
				return (object)inspectedCrest != null;
			}
			return true;
		}
	}

	private static bool EditingText
	{
		get
		{
			switch (GUI.GetNameOfFocusedControl())
			{
			case "player:name":
			case "equipment:search":
			case "appearance:hex":
				return true;
			default:
				return false;
			}
		}
	}

	private void Appearance(PlayerSlot p)
	{
		if (nicknameFor != selected)
		{
			nickname = s.Settings.Name(selected);
			nicknameFor = selected;
		}
		GUILayout.BeginHorizontal();
		Label("Nombre");
		nickname = MenuArt.TextField("player:name", nickname, 20, 290f);
		if (MenuArt.Button("Guardar nombre", small))
		{
			s.Settings.Name(selected, nickname);
		}
		GUILayout.EndHorizontal();
		GUILayout.Space(12f);
		GUILayout.BeginHorizontal();
		if (MenuArt.Button("Tela de Hornet", small, editCloth) && !editCloth)
		{
			editCloth = true;
			hexFor = -1;
		}
		if (MenuArt.Button("HUD y nombre", small, !editCloth) && editCloth)
		{
			editCloth = false;
			hexFor = -1;
		}
		GUILayout.EndHorizontal();
		bool flag = MenuArt.Toggle("appearance:linked", "Usar el mismo color en tela e interfaz", s.Settings.Linked(selected), text);
		if (flag != s.Settings.Linked(selected))
		{
			s.Settings.Linked(selected, flag);
			hexFor = -1;
		}
		if (editCloth)
		{
			bool flag2 = MenuArt.Toggle("appearance:original", "Conservar la tela roja del juego", s.Settings.OriginalCloth(selected), text);
			if (flag2 != s.Settings.OriginalCloth(selected))
			{
				s.Settings.OriginalCloth(selected, flag2);
			}
			if (!s.Settings.TintPlayers.Value && MenuArt.Button("Activar colores de tela para el grupo", small))
			{
				s.Settings.TintPlayers.Value = true;
			}
		}
		bool enabled = GUI.enabled;
		GUI.enabled = enabled && (!editCloth || !s.Settings.OriginalCloth(selected));
		RgbValue other = s.Settings.ColorValue(selected, editCloth);
		if (hexFor != selected || hexCloth != editCloth)
		{
			hex = other.Hex;
			hexFor = selected;
			hexCloth = editCloth;
			hexError = "";
		}
		GUILayout.BeginHorizontal();
		Label("Color  #" + other.Hex);
		MenuArt.Solid(GUILayoutUtility.GetRect(70f, 30f, GUILayout.Width(70f)), new Color((float)(int)other.R / 255f, (float)(int)other.G / 255f, (float)(int)other.B / 255f));
		GUILayout.EndHorizontal();
		for (int i = 0; i < 2; i++)
		{
			GUILayout.BeginHorizontal();
			for (int j = 0; j < 4; j++)
			{
				int num = i * 4 + j;
				Color color = LocalSettings.Palette[num];
				RgbValue rgbValue = RgbValue.From(color.r, color.g, color.b);
				Rect rect = GUILayoutUtility.GetRect(GUIContent.none, small, GUILayout.Height(36f), GUILayout.ExpandWidth(expand: true));
				if (MenuArt.Button(rect, ColorNames[num], small, other.Equals(rgbValue), "appearance:preset:" + num))
				{
					SetAppearanceColor(p, rgbValue);
				}
				MenuArt.Solid(new Rect(rect.x + 8f, rect.center.y - 5f, 10f, 10f), new Color(color.r, color.g, color.b));
			}
			GUILayout.EndHorizontal();
			GUILayout.Space(4f);
		}
		int r = (int)MenuArt.Slider("appearance:red", "Rojo", (int)other.R, 0f, 255f, 1f, "", text, muted, small);
		int g = (int)MenuArt.Slider("appearance:green", "Verde", (int)other.G, 0f, 255f, 1f, "", text, muted, small);
		int b = (int)MenuArt.Slider("appearance:blue", "Azul", (int)other.B, 0f, 255f, 1f, "", text, muted, small);
		RgbValue color2 = new RgbValue(r, g, b);
		if (!color2.Equals(other))
		{
			SetAppearanceColor(p, color2);
		}
		GUILayout.BeginHorizontal();
		Label("Hexadecimal");
		hex = MenuArt.TextField("appearance:hex", hex, 7, 170f);
		if (MenuArt.Button("Aplicar color", small))
		{
			if (RgbValue.TryHex(hex, out var color3))
			{
				SetAppearanceColor(p, color3);
			}
			else
			{
				hexError = "Escribe seis dígitos, por ejemplo 53B9FF.";
			}
		}
		GUILayout.EndHorizontal();
		if (hexError.Length > 0)
		{
			Label(hexError, secondary: true);
		}
		GUI.enabled = enabled;
		if (editCloth)
		{
			MenuArt.Divider();
			bool enabled2 = GUI.enabled;
			GUI.enabled = enabled2 && !s.Settings.OriginalCloth(selected);
			float num2 = MenuArt.Slider("appearance:strength", "Intensidad del color", s.Settings.ClothStrength(selected), 0f, 1f, 0.05f, "", text, muted, small);
			if (num2 != s.Settings.ClothStrength(selected))
			{
				s.Settings.ClothStrength(selected, num2);
			}
			GUI.enabled = enabled2;
			Label("Los pliegues conservan sus sombras. Las máscaras, los contornos y los destellos mantienen su aspecto.", secondary: true);
		}
		else
		{
			MenuArt.Divider();
			Rect rect2 = GUILayoutUtility.GetRect(200f, 142f, GUILayout.ExpandWidth(expand: true));
			hud.Preview(rect2, selected);
		}
		GUILayout.Space(10f);
		if (MenuArt.Button("Restaurar aspecto de este jugador", small))
		{
			s.Settings.ResetAppearance(selected);
			hexFor = -1;
			s.ApplyAppearance(p);
		}
		if (s.Appearance.LastError.Length > 0)
		{
			Label(s.Appearance.LastError, secondary: true);
		}
	}

	private void SetAppearanceColor(PlayerSlot p, RgbValue color)
	{
		s.Settings.ColorValue(selected, color, editCloth);
		hex = color.Hex;
		hexError = "";
		s.ApplyAppearance(p);
	}

	private void ResetEquipment()
	{
		inspectedTool = null;
		inspectedCrest = null;
		choice = -1;
		extraChoice = false;
		equipmentActor = default;
		equipmentCrest = (equipmentQuery = (equipmentReturnId = (descriptionRaw = (descriptionPlain = ""))));
		equipmentPage = 0;
		filteredSource = null;
		filteredTools = Array.Empty<ToolItem>();
		equipmentScroll = Vector2.zero;
	}

	private void CloseEquipmentInfo()
	{
		inspectedTool = null;
		inspectedCrest = null;
		descriptionRaw = (descriptionPlain = "");
		scroll = equipmentScroll;
		nav.Prefer(equipmentReturnId);
	}

	private void Inspect(ToolItem tool, string id)
	{
		inspectedTool = tool;
		inspectedCrest = null;
		equipmentReturnId = id;
		equipmentScroll = scroll;
		scroll = Vector2.zero;
		descriptionRaw = "";
		nav.Prefer("equipment:back");
		GUIUtility.ExitGUI();
	}

	private void Inspect(ToolCrest crest, string id)
	{
		inspectedCrest = crest;
		inspectedTool = null;
		equipmentReturnId = id;
		equipmentScroll = scroll;
		scroll = Vector2.zero;
		descriptionRaw = "";
		nav.Prefer("equipment:back");
		GUIUtility.ExitGUI();
	}

	private void Equipment(PlayerSlot p)
	{
		if (MenuArt.Button("Equiparnos todos a la vez", button, selected: false, "equipment:group-page"))
		{
			Safe(OpenEquipmentBoard);
		}
		if (!p.Ready)
		{
			ResetEquipment();
			Label("Únete y cierra F8 antes de abrir el equipo de esta plaza.");
			return;
		}
		using (s.Context.Enter(p))
		{
			ToolCrest crestByName = ToolItemManager.GetCrestByName(p.Data.CurrentCrestID);
			if (equipmentActor != p.Handle || equipmentCrest != p.Data.CurrentCrestID)
			{
				ResetEquipment();
				equipmentActor = p.Handle;
				equipmentCrest = p.Data.CurrentCrestID;
				crests = PlayerEquipment.Crests();
				tools = PlayerEquipment.Tools();
				extras = PlayerEquipment.Extras();
			}
			string text = PlayerEquipment.Restriction(p);
			bool flag = PlayerEquipment.CanChange(s, p);
			if (InspectingEquipment)
			{
				EquipmentInfo(p, crestByName, flag);
				return;
			}
			Heading("EQUIPO · " + s.Settings.Name(p.Index));
			PartyPanel partyPanel = this;
			string label;
			if (text.Length > 0)
			{
				label = text;
			}
			else
			{
				label = (flag ? "En el banco · puedes cambiar y reponer el equipo." : "Puedes consultar el equipo. Acércate al banco donde descansa P1 para cambiarlo.");
			}
			partyPanel.Label(label, secondary: true);
			Label("Selecciona una herramienta o blasón para leer sus efectos antes de equiparlo.", secondary: true);
			bool enabled = GUI.enabled;
			GUI.enabled = enabled & flag;
			if (MenuArt.Button("Descansar y reponer", small, selected: false, "equipment:rest"))
			{
				Safe(() =>
				{
					s.Benches.Rest(p);
				});
			}
			GUI.enabled = enabled;
			if ((bool)crestByName && choice >= 0 && (extraChoice ? (choice < extras.Length) : (choice < crestByName.Slots.Length)))
			{
				if (MenuArt.Button("Volver a las ranuras", small, selected: false, "equipment:slots"))
				{
					choice = -1;
					scroll = Vector2.zero;
					nav.Prefer("current:crest");
					GUIUtility.ExitGUI();
				}
				ToolCatalog(p, crestByName, flag);
				return;
			}
			if ((bool)crestByName)
			{
				MenuArt.Divider();
				Label("BLASÓN ACTUAL", secondary: true);
				if (EquipmentCard("current:crest", s.HudArt.Request(crestByName.CrestSprite), PlayerEquipment.Name(crestByName), "Consultar efectos y ranuras", selected: true))
				{
					Inspect(crestByName, "current:crest");
				}
				Label("HERRAMIENTAS EQUIPADAS", secondary: true);
				List<ToolCrestsData.SlotData> slots = p.Data.ToolEquips.GetData(crestByName.name).Slots;
				for (int num = 0; num < crestByName.Slots.Length; num += 2)
				{
					GUILayout.BeginHorizontal();
					for (int num2 = 0; num2 < 2; num2++)
					{
						int num3 = num + num2;
						if (num3 >= crestByName.Slots.Length)
						{
							GUILayout.Space(420f);
							continue;
						}
						bool flag2 = PlayerEquipment.SlotUnlocked(p, crestByName, num3);
						string text2 = ((slots != null && num3 < slots.Count) ? (slots[num3].EquippedTool ?? "") : "");
						ToolItem toolItem = (string.IsNullOrEmpty(text2) ? null : ToolItemManager.GetToolByName(text2));
						PartyPanel partyPanel2 = this;
						string id = "slot:" + num3;
						NativeHudArt.Image? image = (toolItem ? s.HudArt.Request(toolItem.InventorySpriteModified) : null);
						string label2;
						if ((bool)toolItem)
						{
							label2 = PlayerEquipment.Name(toolItem);
						}
						else
						{
							label2 = (flag2 ? "Ranura vacía" : "Ranura bloqueada");
						}
						if (partyPanel2.EquipmentCard(id, image, label2, SlotLabel(crestByName, num3), choice == num3 && !extraChoice, !flag2))
						{
							if (flag2)
							{
								choice = num3;
								extraChoice = false;
								equipmentPage = 0;
								equipmentQuery = "";
								scroll = Vector2.zero;
								nav.Prefer("equipment:search");
								GUIUtility.ExitGUI();
							}
							else
							{
								s.Status = "Esta ranura necesita su desbloqueo de la campaña.";
							}
						}
					}
					GUILayout.EndHorizontal();
					GUILayout.Space(5f);
				}
				for (int num4 = 0; num4 < extras.Length; num4++)
				{
					PlayerEquipment.ExtraSlot extraSlot = extras[num4];
					string equippedTool = p.Data.ExtraToolEquips.GetData(extraSlot.Id).EquippedTool;
					ToolItem toolItem2 = (string.IsNullOrEmpty(equippedTool) ? null : ToolItemManager.GetToolByName(equippedTool));
					if (EquipmentCard("extra:" + extraSlot.Id, toolItem2 ? s.HudArt.Request(toolItem2.InventorySpriteModified) : null, toolItem2 ? PlayerEquipment.Name(toolItem2) : "Ranura extra vacía", LocalText.T("Extra") + " · " + LocalText.T(PlayerEquipment.Kind(extraSlot.Type)), choice == num4 && extraChoice))
					{
						choice = num4;
						extraChoice = true;
						equipmentPage = 0;
						equipmentQuery = "";
						nav.Prefer("equipment:search");
						GUIUtility.ExitGUI();
					}
				}
			}
			MenuArt.Divider();
			Label("BLASONES DE LA CAMPAÑA", secondary: true);
			for (int num5 = 0; num5 < crests.Length; num5 += 3)
			{
				GUILayout.BeginHorizontal();
				for (int num6 = 0; num6 < 3; num6++)
				{
					int num7 = num5 + num6;
					if (num7 >= crests.Length)
					{
						GUILayout.Space(280f);
						continue;
					}
					ToolCrest toolCrest = crests[num7];
					if ((bool)toolCrest && EquipmentCard("crest:" + toolCrest.name, s.HudArt.Request(toolCrest.IsUnlocked ? toolCrest.CrestSprite : toolCrest.CrestSilhouette), PlayerEquipment.Name(toolCrest), (!toolCrest.IsUnlocked) ? "Bloqueado" : ((crestByName == toolCrest) ? "Equipado · consultar" : "Consultar"), crestByName == toolCrest, !toolCrest.IsUnlocked))
					{
						Inspect(toolCrest, "crest:" + toolCrest.name);
					}
				}
				GUILayout.EndHorizontal();
				GUILayout.Space(5f);
			}
		}
	}

	private void ToolCatalog(PlayerSlot p, ToolCrest crest, bool canChange)
	{
		ToolItemType kind = (extraChoice ? extras[choice].Type : crest.Slots[choice].Type);
		MenuArt.Divider();
		Label(LocalText.F("ELEGIR · {0}", extraChoice ? (LocalText.T("Extra") + " · " + LocalText.T(PlayerEquipment.Kind(kind))) : SlotLabel(crest, choice)), secondary: true);
		bool enabled = GUI.enabled;
		GUI.enabled = (enabled & canChange) && (extraChoice || !EquipmentEdit.Required(crest.Slots[choice]));
		if (MenuArt.Button("Vaciar esta ranura", small, selected: false, "equipment:empty"))
		{
			Change(p, () =>
			{
				if (extraChoice)
				{
					PlayerEquipment.Extra(s, p, extras[choice], null);
				}
				else
				{
					PlayerEquipment.Slot(s, p, crest, choice, null);
				}
			});
		}
		GUI.enabled = enabled;
		GUILayout.BeginHorizontal();
		Label("Buscar");
		string text = MenuArt.TextField("equipment:search", equipmentQuery, 64, 380f);
		if (text != equipmentQuery)
		{
			equipmentQuery = text;
			equipmentPage = 0;
		}
		if (MenuArt.Button("Limpiar", small, selected: false, "equipment:clear"))
		{
			equipmentQuery = "";
			equipmentPage = 0;
			GUI.FocusControl(null);
		}
		GUILayout.EndHorizontal();
		if (filteredSource != tools || filteredQuery != equipmentQuery || filteredKind != kind)
		{
			filteredSource = tools;
			filteredQuery = equipmentQuery;
			filteredKind = kind;
			filteredTools = tools.Where((ToolItem t) => (bool)t && t.Type == kind && t.IsUnlockedNotHidden && EquipmentText.Matches(PlayerEquipment.Name(t), equipmentQuery)).ToArray();
		}
		CatalogPage catalogPage = new CatalogPage(filteredTools.Length, equipmentPage);
		equipmentPage = catalogPage.Page;
		Label(LocalText.F("Herramientas · {0} · Página {1} / {2}", filteredTools.Length, catalogPage.Page + 1, catalogPage.Pages), secondary: true);
		for (int num = 0; num < catalogPage.Count; num += 2)
		{
			GUILayout.BeginHorizontal();
			for (int num2 = 0; num2 < 2; num2++)
			{
				int num3 = num + num2;
				if (num3 >= catalogPage.Count)
				{
					GUILayout.Space(420f);
					continue;
				}
				ToolItem toolItem = filteredTools[catalogPage.Start + num3];
				string text2 = ToolLocation(p, crest, toolItem.name);
				if (EquipmentCard("tool:" + toolItem.name, s.HudArt.Request(toolItem.InventorySpriteModified), PlayerEquipment.Name(toolItem), (text2.Length > 0) ? text2 : "Consultar efectos", text2.Length > 0))
				{
					Inspect(toolItem, "tool:" + toolItem.name);
				}
			}
			GUILayout.EndHorizontal();
			GUILayout.Space(5f);
		}
		if (catalogPage.Count == 0)
		{
			Label("No hay herramientas que coincidan con esta búsqueda.", secondary: true);
		}
		if (catalogPage.Pages > 1)
		{
			GUILayout.BeginHorizontal();
			GUI.enabled = enabled && catalogPage.Page > 0;
			if (MenuArt.Button("Anterior", small, selected: false, "equipment:previous"))
			{
				equipmentPage--;
				GUIUtility.ExitGUI();
			}
			GUI.enabled = enabled && catalogPage.Page + 1 < catalogPage.Pages;
			if (MenuArt.Button("Siguiente", small, selected: false, "equipment:next"))
			{
				equipmentPage++;
				GUIUtility.ExitGUI();
			}
			GUI.enabled = enabled;
			GUILayout.EndHorizontal();
		}
	}

	private void EquipmentInfo(PlayerSlot p, ToolCrest? current, bool canChange)
	{
		if (MenuArt.Button(LocalText.F("Volver al equipo de {0}", s.Settings.Name(p.Index)), small, selected: false, "equipment:back"))
		{
			CloseEquipmentInfo();
			GUIUtility.ExitGUI();
		}
		bool flag = (object)inspectedTool != null && (bool)inspectedTool;
		bool flag2 = (object)inspectedCrest != null && (bool)inspectedCrest;
		if (!flag && !flag2)
		{
			Label("Este objeto ya no está disponible.");
			return;
		}
		string label = (flag ? PlayerEquipment.Name(inspectedTool) : PlayerEquipment.Name(inspectedCrest));
		NativeHudArt hudArt = s.HudArt;
		Sprite sprite;
		if (flag)
		{
			sprite = inspectedTool.InventorySpriteModified;
		}
		else
		{
			sprite = (inspectedCrest.IsUnlocked ? inspectedCrest.CrestSprite : inspectedCrest.CrestSilhouette);
		}
		NativeHudArt.Image image = hudArt.Request(sprite);
		Rect rect = GUILayoutUtility.GetRect(200f, 156f, GUILayout.ExpandWidth(expand: true));
		MenuArt.Solid(rect, MenuArt.Tone(SilkMenuStyle.Well, 0.75f));
		MenuArt.NativeIcon(new Rect(rect.x + 10f, rect.y + 8f, 140f, 140f), image, MenuArt.Paper);
		MenuArt.LabelFitted(new Rect(rect.x + 167f, rect.y + 19f, rect.width - 185f, 44f), label, title, 17);
		LocalText.Label(new Rect(rect.x + 169f, rect.y + 70f, rect.width - 187f, 30f), flag ? PlayerEquipment.Kind(inspectedTool.Type) : "Blasón", this.text);
		LocalText.Label(new Rect(rect.x + 169f, rect.y + 107f, rect.width - 187f, 28f), LocalText.F("Equipo de {0}", s.Settings.Name(p.Index)), muted);
		string text = (flag ? inspectedTool.Description.ToString() : inspectedCrest.Description.ToString());
		if (text != descriptionRaw)
		{
			descriptionRaw = text;
			descriptionPlain = EquipmentText.Plain(text);
		}
		GUILayout.Space(12f);
		Label((descriptionPlain.Length > 0) ? descriptionPlain : "Este objeto no proporciona una descripción.");
		MenuArt.Divider();
		bool enabled = GUI.enabled;
		if (flag2)
		{
			ToolCrest chosen = inspectedCrest;
			Label(LocalText.F("{0} ranuras · {1}", chosen.Slots.Length, LocalText.T(chosen.IsUnlocked ? "Desbloqueado" : "Bloqueado")), secondary: true);
			for (int i = 0; i < chosen.Slots.Length; i++)
			{
				Label(SlotLabel(chosen, i) + (PlayerEquipment.SlotUnlocked(p, chosen, i) ? "" : LocalText.T(" · bloqueada")), secondary: true);
			}
			GUI.enabled = (enabled & canChange) && chosen.IsUnlocked && chosen.IsVisible && current != chosen;
			if (MenuArt.Button((current == chosen) ? "Blasón equipado" : "Equipar este blasón", button, selected: false, "equipment:equip-crest"))
			{
				Change(p, () =>
				{
					PlayerEquipment.Crest(s, p, chosen);
				});
			}
		}
		else
		{
			ToolItem item = inspectedTool;
			if (item.DisplayAmountText)
			{
				Label(LocalText.F("Usos de {0} · {1} / {2}", s.Settings.Name(p.Index), Math.Max(0, p.Data.GetToolData(item.name).AmountLeft), Math.Max(0, ToolItemManager.GetToolStorageAmount(item))));
			}
			if (item.Usage.SilkRequired > 0)
			{
				Label(LocalText.F("Coste de seda · {0}", item.Usage.SilkRequired), secondary: true);
			}
			string text2 = (current ? ToolLocation(p, current, item.name) : "");
			Label((text2.Length > 0) ? LocalText.F("Equipado en {0}", text2) : "Sin equipar", secondary: true);
			Label("DÓNDE EQUIPAR", secondary: true);
			bool flag3 = false;
			if ((bool)current)
			{
				for (int num = 0; num < current.Slots.Length; num++)
				{
					if (current.Slots[num].Type != item.Type || !PlayerEquipment.SlotUnlocked(p, current, num))
					{
						continue;
					}
					int index = num;
					flag3 = true;
					bool flag4 = EquippedAt(p, current, index) == item.name;
					GUI.enabled = (enabled & canChange) && item.IsUnlockedNotHidden && !flag4;
					if (MenuArt.Button(SlotLabel(current, index) + LocalText.T(flag4 ? " · equipada" : " · equipar"), small, flag4, "equipment:target:" + index))
					{
						Change(p, () =>
						{
							PlayerEquipment.Slot(s, p, current, index, item);
						});
					}
				}
			}
			for (int num2 = 0; num2 < extras.Length; num2++)
			{
				PlayerEquipment.ExtraSlot slot = extras[num2];
				if (slot.Type != item.Type)
				{
					continue;
				}
				flag3 = true;
				bool flag5 = p.Data.ExtraToolEquips.GetData(slot.Id).EquippedTool == item.name;
				GUI.enabled = (enabled & canChange) && item.IsUnlockedNotHidden && !flag5;
				if (MenuArt.Button(LocalText.T("Extra") + " · " + LocalText.T(PlayerEquipment.Kind(slot.Type)) + LocalText.T(flag5 ? " · equipada" : " · equipar"), small, flag5, "equipment:target-extra:" + slot.Id))
				{
					Change(p, () =>
					{
						PlayerEquipment.Extra(s, p, slot, item);
					});
				}
			}
			if (!flag3)
			{
				Label("Tu blasón no tiene una ranura abierta compatible.", secondary: true);
			}
			if (text2.Length > 0)
			{
				Label("Elegir otra ranura mueve esta herramienta dentro de tu equipo. Los otros blasones conservan su configuración.", secondary: true);
			}
		}
		GUI.enabled = enabled;
		if (!canChange)
		{
			string text3 = PlayerEquipment.Restriction(p);
			Label((text3.Length > 0) ? text3 : "Para equipar, acerca esta Hornet al banco donde descansa P1. Puedes seguir consultando los objetos.", secondary: true);
		}
	}

	private static string SlotLabel(ToolCrest crest, int index)
	{
		ToolCrest.SlotInfo slotInfo = crest.Slots[index];
		ToolItemType type = slotInfo.Type;
		bool flag = ((type == ToolItemType.Red || type == ToolItemType.Skill) ? true : false);
		string text = ((!flag) ? "" : (slotInfo.AttackBinding switch
		{
			AttackToolBinding.Up => " · arriba", 
			AttackToolBinding.Down => " · abajo", 
			_ => " · principal", 
		}));
		string text2 = text;
		return LocalText.F("Ranura {0}", index + 1) + " · " + LocalText.T(PlayerEquipment.Kind(slotInfo.Type)) + LocalText.T(text2);
	}

	private static string EquippedAt(PlayerSlot p, ToolCrest crest, int index)
	{
		List<ToolCrestsData.SlotData> slots = p.Data.ToolEquips.GetData(crest.name).Slots;
		if (slots == null || index >= slots.Count)
		{
			return "";
		}
		return slots[index].EquippedTool ?? "";
	}

	private string ToolLocation(PlayerSlot p, ToolCrest crest, string id)
	{
		for (int i = 0; i < crest.Slots.Length; i++)
		{
			if (EquippedAt(p, crest, i) == id)
			{
				return SlotLabel(crest, i);
			}
		}
		PlayerEquipment.ExtraSlot[] array = extras;
		for (int j = 0; j < array.Length; j++)
		{
			PlayerEquipment.ExtraSlot extraSlot = array[j];
			if (p.Data.ExtraToolEquips.GetData(extraSlot.Id).EquippedTool == id)
			{
				return LocalText.T("Extra") + " · " + LocalText.T(PlayerEquipment.Kind(extraSlot.Type));
			}
		}
		return "";
	}

	private void DrawRoster(float left, float top)
	{
		Rect r = MenuArt.At(PartyPanelLayout.Sidebar, left, top);
		MenuArt.Solid(r, MenuArt.Tone(SilkMenuStyle.Selected, 0.13f));
		MenuArt.Solid(new Rect(r.xMax + 10f, r.y + 18f, 1f, r.height - 36f), EquipmentSilkArt.Alpha(MenuArt.Thread, 0.23f));
		LocalText.Label(MenuArt.At(PartyPanelLayout.PlayersLabel, left, top), "JUGADORES", muted);
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			object obj;
			if (s.Bound || playerSlot.Index != 0)
			{
				if (s.Bound || playerSlot.Index <= 0)
				{
					if (playerSlot.Error.Length <= 0)
					{
						if (playerSlot.Connected || !playerSlot.Requested)
						{
							if (!playerSlot.Down)
							{
								PartyTransports transports = s.Transports;
								if (transports != null && transports.Has(playerSlot))
								{
									obj = "En viaje";
								}
								else if (playerSlot.Ready)
								{
									obj = ((playerSlot.Index == 0) ? "Principal" : "En partida");
								}
								else
								{
									obj = (playerSlot.Requested ? "Preparando" : "Libre");
								}
							}
							else
							{
								obj = "Recuperándose";
							}
						}
						else
						{
							obj = "Sin conexión";
						}
					}
					else
					{
						obj = "Revisar";
					}
				}
				else
				{
					obj = ((s.Lobby.Get(playerSlot.Index).Error.Length > 0) ? "Revisar" : s.Lobby.State(playerSlot.Index));
				}
			}
			else
			{
				obj = "Principal";
			}
			string label = (string)obj;
			Rect r2 = MenuArt.At(PartyPanelLayout.Player(playerSlot.Index), left, top);
			bool flag = playerSlot.Index == selected && MenuPages.Personal(tab);
			bool flag2 = MenuArt.Button(r2, "", button, flag, "player:" + playerSlot.Index);
			Color color = PlayerSlot.Colors[playerSlot.Index];
			color.a = ((flag || playerSlot.Requested || (!s.Bound && playerSlot.Index > 0 && s.Lobby.Has(playerSlot.Index))) ? 1f : 0.6f);
			EquipmentSilkArt.Glyph(new Rect(r2.x + 11f, r2.y + 12f, 23f, 23f), EquipmentGlyph.SilkKnot, color);
			GUI.color = MenuArt.Paper;
			MenuArt.LabelFitted(new Rect(r2.x + 45f, r2.y + 2f, r2.width - 66f, 26f), s.Settings.Name(playerSlot.Index), slotName, 13, localize: false);
			GUI.color = MenuArt.Muted;
			MenuArt.LabelFitted(new Rect(r2.x + 45f, r2.y + 27f, r2.width - 60f, 17f), label, slotState);
			GUI.color = Color.white;
			if (flag)
			{
				EquipmentSilkArt.Glyph(new Rect(r2.xMax - 17f, r2.center.y - 7f, 14f, 14f), EquipmentGlyph.Pointer, MenuArt.Gold, flipX: true);
			}
			if (flag2 && (playerSlot.Index != selected || !MenuPages.Personal(tab)))
			{
				int index = playerSlot.Index;
				Navigate(() =>
				{
					DisposeEditor();
					selected = index;
					tab = (MenuPages.Personal(tab) ? tab : 0);
					controllerMode = (s.Slots[index].Requested && s.Slots[index].Device != InputDevice.Null) || (!s.Bound && index > 0 && s.Lobby.Has(index) && s.Lobby.Get(index).Kind.Value == "controller");
					scroll = Vector2.zero;
					Catalog();
					nicknameFor = -1;
					nav.Prefer("player:" + selected);
					GUIUtility.ExitGUI();
				});
			}
		}
		LocalText.Label(MenuArt.At(PartyPanelLayout.SessionLabel, left, top), "PARTIDA", muted);
		for (int num = 0; num < 4; num++)
		{
			int num2 = num + 3;
			Rect r3 = MenuArt.At(PartyPanelLayout.Session(num), left, top);
			if (MenuArt.Button(r3, Tabs[num2], small, tab == num2, "tab:" + num2))
			{
				OpenTab(num2);
			}
			EquipmentSilkArt.Glyph(new Rect(r3.x + 12f, r3.center.y - 11f, 22f, 22f), (EquipmentGlyph)(16 + num), (tab == num2) ? MenuArt.Gold : MenuArt.Paper);
		}
		if (MenuArt.Button(MenuArt.At(PartyPanelLayout.RemotePlay, left, top), Tabs[8], small, tab == 8, "remote-play:help"))
		{
			OpenTab(8);
		}
	}

	private void DifficultyOptions()
	{
		Label("DIFICULTAD DEL GRUPO", secondary: true);
		GUILayout.BeginHorizontal();
		for (int i = 0; i < DifficultyNames.Length; i++)
		{
			if (MenuArt.Button(DifficultyNames[i], button, s.Settings.Difficulty.Value == i, "difficulty:" + i))
			{
				s.Settings.Difficulty.Value = i;
			}
		}
		GUILayout.EndHorizontal();
		Label("Más dificultad, menos daño para cada jugador.");
		int num = (s.Bound ? s.Damage.Living : Math.Max(1, s.Lobby.Count));
		double num2 = DamageRules.PartyFactor(s.Settings.Difficulty.Value, num);
		Label(LocalText.F("Reducción del {0}% de daño por jugador con {1} jugadores.", ((1.0 - num2) * 100.0).ToString("0.#"), num), secondary: true);
		Label("Se aplica a todos los ataques, herramientas y habilidades.", secondary: true);
		if (s.Settings.Difficulty.Value == 3)
		{
			Label("Experto: el daño de un jugador se reparte entre todo el grupo.", secondary: true);
		}
		if (MenuArt.Button("Restaurar dificultad normal", small, selected: false, "combat:reset"))
		{
			s.Settings.ResetDifficulty();
		}
	}

	private void LobbyPlayer(PlayerSlot p)
	{
		Label("Prepara el grupo antes de empezar. Los controles se guardan con Aplicar cambios.", secondary: true);
		if (p.Index == 0)
		{
			PrimaryLobbyControls();
			return;
		}
		if (s.Lobby.Has(p.Index))
		{
			PartyLobby.Seat seat = s.Lobby.Get(p.Index);
			Label(s.Lobby.State(p.Index));
			Label(seat.Device?.Name ?? "Selecciona un mando", secondary: true);
			if (MenuArt.Button("Cambiar dispositivo", small))
			{
				Safe(() =>
				{
					s.Lobby.Remove(p.Index);
					DisposeEditor();
				});
			}
			if (MenuArt.Button("Asignar controles", button))
			{
				OpenTab(1);
			}
			if (MenuArt.Button("Retirar del grupo preparado", small))
			{
				Safe(() =>
				{
					s.Lobby.Remove(p.Index);
				});
			}
		}
		else
		{
			JoinOptions(p);
		}
		MenuArt.Divider();
		if (MenuArt.Button("Nombre y colores", small))
		{
			OpenTab(7);
		}
		Label("Las secuencias protegidas y la búsqueda de suelo seguro pueden retrasar la aparición del grupo.", secondary: true);
	}

	private void PrimaryLobbyControls()
	{
		Label("P1 conserva las asignaciones del juego. Puedes editarlas aquí antes de empezar.", secondary: true);
		if (nativeControls != null)
		{
			if (MenuArt.Button("Abrir teclado de P1", button))
			{
				Navigate(() =>
				{
					nativeControls(obj: false);
				});
			}
			if (MenuArt.Button("Abrir mando de P1", button))
			{
				Navigate(() =>
				{
					nativeControls(obj: true);
				});
			}
		}
		Label("Dispositivo de P1", secondary: true);
		HeroActions primaryActions = s.Lobby.PrimaryActions;
		if (MenuArt.Button("Automático · mandos libres", small, primaryActions != null && !s.Lobby.PrimaryPinned))
		{
			Safe(() =>
			{
				s.Lobby.SelectPrimary(null);
			});
		}
		if (MenuArt.Button("Teclado y ratón", small, s.Lobby.PrimaryPinned && s.Lobby.PrimaryReservation == InputDevice.Null))
		{
			Safe(() =>
			{
				s.Lobby.SelectPrimary(InputDevice.Null);
			});
		}
		foreach (InputDevice device2 in InputManager.Devices)
		{
			InputDevice device = device2;
			if (device.IsAttached && !s.Lobby.Reserved(device) && MenuArt.Button(LocalText.F("Mando {0} · {1}", InputManager.Devices.IndexOf(device) + 1, device.Name), small, primaryActions?.Device == device))
			{
				Safe(() =>
				{
					s.Lobby.SelectPrimary(device);
				});
			}
		}
		Label("Pulsa Start en un mando libre para unirte.", secondary: true);
		Label("Los mandos reservados para P2–P8 no controlan a P1. Reasigna un mando desconectado antes de empezar.", secondary: true);
	}

	internal PartyPanel(LocalSession s, Action close, Action capture, Action folder, Func<string> diagnostic, PartyHud hud, Action<bool>? nativeControls = null)
	{
		this.nativeControls = nativeControls;
		this.s = s;
		this.close = close;
		this.capture = capture;
		this.folder = folder;
		this.diagnostic = diagnostic;
		this.hud = hud;
		equipmentBoard = new PartyEquipmentBoard(s, () =>
		{
			nav.Closed();
			nav.Prefer("equipment:group");
		});
	}

	private void Styles()
	{
		if (title == null)
		{
			title = MenuArt.LabelStyle(32, TextAnchor.MiddleCenter);
			text = MenuArt.LabelStyle(18);
			muted = MenuArt.LabelStyle(14);
			muted.normal.textColor = MenuArt.Muted;
			subtitle = MenuArt.LabelStyle(14, TextAnchor.MiddleCenter);
			subtitle.normal.textColor = MenuArt.Muted;
			button = MenuArt.ButtonStyle(GUI.skin.button);
			small = new GUIStyle(button)
			{
				fontSize = 15,
				fixedHeight = 36f
			};
			icon = new GUIStyle(small)
			{
				padding = new RectOffset(),
				fixedHeight = 28f
			};
			slotName = MenuArt.LabelStyle(18);
			slotState = MenuArt.LabelStyle(12);
			slotState.normal.textColor = MenuArt.Muted;
		}
		Font font = MenuArt.Font;
		GUIStyle? gUIStyle = title;
		GUIStyle? gUIStyle2 = text;
		GUIStyle? gUIStyle3 = muted;
		GUIStyle? gUIStyle4 = subtitle;
		GUIStyle? gUIStyle5 = button;
		GUIStyle? gUIStyle6 = small;
		GUIStyle? gUIStyle7 = icon;
		GUIStyle? gUIStyle8 = slotName;
		Font font2 = (slotState.font = font);
		Font font4 = (gUIStyle8.font = font2);
		Font font6 = (gUIStyle7.font = font4);
		Font font8 = (gUIStyle6.font = font6);
		Font font10 = (gUIStyle5.font = font8);
		Font font12 = (gUIStyle4.font = font10);
		Font font14 = (gUIStyle3.font = font12);
		Font font16 = (gUIStyle2.font = font14);
		gUIStyle.font = font16;
	}

	private void Safe(Action action)
	{
		try
		{
			action();
		}
		catch (Exception ex) when (!(ex is ExitGUIException))
		{
			s.ReportFlow("menu", ex.Message);
			s.Status = LocalText.UserError(ex.Message);
		}
	}

	private void Catalog()
	{
		ResetEquipment();
		Safe(() =>
		{
			if (!s.Bound)
			{
				return;
			}
			using (s.Context.Enter(s.Slots[selected].Ready ? s.Slots[selected] : s.Primary))
			{
				crests = PlayerEquipment.Crests();
				tools = PlayerEquipment.Tools();
				extras = PlayerEquipment.Extras();
				choice = -1;
			}
		});
	}

	internal void Tick()
	{
		if (equipmentBoard.Active)
		{
			equipmentBoard.Tick();
			return;
		}
		s.Lobby.PreferredJoinSeat = (MenuPages.Personal(tab) ? selected : (-1));
		bool flag = reconnectSeat >= 0;
		if (flag)
		{
			ReconnectTick();
		}
		PanelNavigation panelNavigation = nav;
		int num;
		if (!flag)
		{
			BindingEditor? bindingEditor = editor;
			num = ((bindingEditor != null && bindingEditor.WaitingAction >= 0) ? 1 : 0);
		}
		else
		{
			num = 1;
		}
		panelNavigation.Poll((byte)num != 0);
		if (!navigation.Pending && !flag)
		{
			editor?.Tick();
		}
	}

	internal void DisplayChanged()
	{
		nav.DisplayChanged();
		equipmentBoard.DisplayChanged();
		MenuArt.ResetHelp();
		editor?.CancelListen();
		CancelReconnect();
	}

	internal bool RequestClose()
	{
		BindingEditor? bindingEditor = editor;
		if (bindingEditor == null || !bindingEditor.Dirty)
		{
			return true;
		}
		draftError = "";
		editor.CancelListen();
		navigation.Request(dirty: true, close);
		return false;
	}

	private void Navigate(Action destination)
	{
		draftError = "";
		GUI.FocusControl(null);
		editor?.CancelListen();
		CancelReconnect();
		navigation.Request(editor?.Dirty ?? false, destination);
		if (navigation.Pending)
		{
			GUIUtility.ExitGUI();
		}
	}

	private void CloseFromGui()
	{
		close();
		GUIUtility.ExitGUI();
	}

	private void OpenEquipmentBoard()
	{
		Navigate(() =>
		{
			DisposeEditor();
			nav.Closed();
			equipmentBoard.Open();
			GUIUtility.ExitGUI();
		});
	}

	private void OpenTab(int destination)
	{
		if (destination == tab)
		{
			return;
		}
		Navigate(() =>
		{
			DisposeEditor();
			bool flag = tab == 8;
			if (destination == 8)
			{
				remotePlayReturnTab = tab;
				remotePlayStatus = "";
			}
			tab = destination;
			s.Trace?.Record("menu", "page " + Tabs[tab], selected + 1);
			choice = -1;
			scroll = Vector2.zero;
			if (tab != 8)
			{
				Catalog();
			}
			PanelNavigation panelNavigation = nav;
			string id = ((tab == 8) ? "remote-play:back" : (flag ? "remote-play:help" : ("tab:" + tab)));
			panelNavigation.Prefer(id);
			GUIUtility.ExitGUI();
		});
	}

	internal void Closed()
	{
		s.Lobby.PreferredJoinSeat = -1;
		if (tab == 8)
		{
			tab = remotePlayReturnTab;
		}
		MenuArt.ResetHelp();
		navigation.Stay();
		CancelReconnect();
		try
		{
			DisposeEditor();
		}
		finally
		{
			equipmentBoard.Closed();
			ResetEquipment();
			scroll = Vector2.zero;
			nav.Closed();
		}
	}

	private void DisposeEditor()
	{
		BindingEditor? bindingEditor = editor;
		editor = null;
		bindingEditor?.Dispose();
	}

	public void Dispose()
	{
		Closed();
	}

	internal object EquipmentSnapshot()
	{
		return equipmentBoard.Snapshot();
	}

	internal void Draw()
	{
		if (equipmentBoard.Active)
		{
			equipmentBoard.Draw();
			return;
		}
		Matrix4x4 matrix = GUI.matrix;
		Color color = GUI.color;
		GUISkin skin = GUI.skin;
		bool enabled = GUI.enabled;
		PanelNavigation current = PanelNavigation.Current;
		bool flag = false;
		MenuViewport menuViewport = MenuViewport.Fit(Screen.width, Screen.height, 1200.0, 850.0);
		float num = (float)menuViewport.Scale;
		if (num <= 0f)
		{
			return;
		}
		try
		{
			GUI.skin = MenuArt.Skin;
			Styles();
			GUI.tooltip = "";
			if (enabled && Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
			{
				Event.current.Use();
				Back();
				GUIUtility.ExitGUI();
			}
			else
			{
				BindingEditor? bindingEditor = editor;
				if (bindingEditor != null && bindingEditor.WaitingAction >= 0 && Event.current.type == EventType.KeyDown)
				{
					Event.current.Use();
				}
				else if (enabled && nav.Key(Event.current, EditingText, reconnectSeat >= 0))
				{
					Event.current.Use();
				}
			}
			if (nav.TakeCancel())
			{
				Back();
				GUIUtility.ExitGUI();
			}
			int num2 = nav.TakePage();
			if (num2 != 0 && !navigation.Pending && tab != 8)
			{
				OpenTab(MenuPages.Next(tab, num2));
			}
			GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, Vector3.one * num);
			nav.Begin(selected | (tab << 4) | (controllerMode ? 256 : 0) | (choice + 1 << 9) | (extraChoice ? 16777216 : 0) | (navigation.Pending ? 33554432 : 0) | (InspectingEquipment ? 67108864 : 0) | ((tab == 4) ? (interfacePage << 27) : 0), navigation.Pending ? "dialog:stay" : ("player:" + selected), num);
			PanelNavigation.Current = nav;
			float num3 = (float)menuViewport.X;
			float num4 = (float)menuViewport.Y;
			GUI.enabled = enabled && !navigation.Pending;
			MenuArt.Panel(new Rect(num3, num4, 1200f, 850f), dim: true, ornament: false);
			MenuArt.Ornament(MenuArt.At(PartyPanelLayout.Ornament, num3, num4));
			GUI.color = Color.white;
			LocalText.Label(MenuArt.At(PartyPanelLayout.Title, num3, num4), "Silksong 8 Player Mod", title);
			LocalText.Label(MenuArt.At(PartyPanelLayout.Subtitle, num3, num4), s.Bound ? ((s.PanelPause.Held ? LocalText.T("PARTIDA EN PAUSA  ·  ") : "") + LocalText.F("{0} / {1} jugadores", Math.Max(1, s.Count), 8)) : LocalText.F("Grupo preparado · {0} / {1}", s.Lobby.Count, 8), subtitle);
			bool enabled2 = GUI.enabled;
			GUI.enabled = enabled2 && s.Bound;
			if (MenuArt.Button(help: (s.Bound && !s.Benches.PartyNear()) ? "No se está cerca del banco." : "Cada jugador elige su blasón y herramientas.", r: MenuArt.At(PartyPanelLayout.GroupEquipment, num3, num4), label: "Equipo del grupo", style: small, selected: false, id: "equipment:group"))
			{
				Safe(OpenEquipmentBoard);
			}
			GUI.enabled = enabled2;
			EquipmentSilkArt.Glyph(MenuArt.At(PartyPanelLayout.PartyMark, num3, num4), EquipmentGlyph.PartyMark, EquipmentSilkArt.Alpha(MenuArt.Gold, 0.8f));
			MenuArt.LabelFitted(MenuArt.At(PartyPanelLayout.PartyCaption, num3, num4), "P1 — P8", subtitle, 12, localize: false);
			DrawRoster(num3, num4);
			GUILayout.BeginArea(MenuArt.At(PartyPanelLayout.Content, num3, num4));
			if (tab == 8)
			{
				DrawRemotePlayHelp();
			}
			else
			{
				DrawStandardPage();
			}
			GUILayout.EndArea();
			BindingEditor? bindingEditor2 = editor;
			string text;
			if (bindingEditor2 != null && bindingEditor2.WaitingAction >= 0)
			{
				text = editor.Status;
			}
			else
			{
				text = ((!string.IsNullOrEmpty(GUI.tooltip)) ? GUI.tooltip : s.Status);
			}
			LocalText.Label(MenuArt.At(PartyPanelLayout.Status, num3, num4), text, muted);
			Rect r = MenuArt.At(PartyPanelLayout.Hint, num3, num4);
			BindingEditor? bindingEditor3 = editor;
			LocalText.Label(r, (bindingEditor3 != null && bindingEditor3.WaitingAction >= 0) ? "Pulsa y suelta el nuevo control  ·  Esc: cancelar asignación" : nav.Hint, muted);
			if (MenuArt.Button(MenuArt.At(PartyPanelLayout.Close, num3, num4), LocalText.F(s.Bound ? "Volver a la partida · {0}" : "Volver al menú principal · {0}", LocalText.Binding(s.Settings.MenuKey.Value.ToString())), small, selected: false, "panel:close"))
			{
				CloseFromGui();
			}
			if (navigation.Pending)
			{
				GUI.enabled = enabled;
				GUI.color = Color.white;
				DrawPending(new Rect(num3 + 280f, num4 + 260f, 760f, 315f));
			}
			string description = (nav.Visible ? nav.Help : GUI.tooltip);
			int allowed;
			if (!navigation.Pending)
			{
				int? num5 = editor?.WaitingAction;
				allowed = ((!num5.HasValue || num5.GetValueOrDefault() < 0) ? 1 : 0);
			}
			else
			{
				allowed = 0;
			}
			MenuArt.Help(description, num, (byte)allowed != 0);
			flag = true;
		}
		finally
		{
			if (flag)
			{
				nav.End();
			}
			PanelNavigation.Current = current;
			GUI.matrix = matrix;
			GUI.color = color;
			GUI.skin = skin;
			GUI.enabled = enabled;
		}
	}

	private void DrawStandardPage()
	{
		if (MenuPages.Personal(tab))
		{
			GUILayout.Label(s.Settings.Name(selected) + "  /  " + LocalText.T(Tabs[tab]), muted);
			GUILayout.BeginHorizontal();
			int[] personalOrder = MenuPages.PersonalOrder;
			for (int i = 0; i < personalOrder.Length; i++)
			{
				int num = personalOrder[i];
				if (MenuArt.Button(Tabs[num], small, tab == num, "tab:" + num))
				{
					OpenTab(num);
				}
			}
			GUILayout.EndHorizontal();
		}
		else
		{
			Rect rect = GUILayoutUtility.GetRect(0f, 36f, GUILayout.ExpandWidth(expand: true));
			LocalText.Label(new Rect(rect.x, rect.y, rect.width - 280f, 36f), "Ajustes compartidos por todo el grupo", muted);
			if (MenuArt.Button(new Rect(rect.xMax - 265f, rect.y, 265f, 36f), LocalText.F("Volver a {0}", s.Settings.Name(selected)), small, selected: false, "page:player"))
			{
				OpenTab(0);
			}
		}
		if (tab == 4)
		{
			InterfaceSections();
		}
		GUILayout.Space(8f);
		MenuArt.Divider();
		nav.ApplyScroll(ref scroll);
		scroll = GUILayout.BeginScrollView(scroll);
		nav.ScrollArea = true;
		PlayerSlot p = s.Slots[selected];
		try
		{
			switch (tab)
			{
			case 0:
				Player(p);
				break;
			case 1:
				Controls(p);
				break;
			case 2:
				Equipment(p);
				break;
			case 3:
				CameraOptions();
				break;
			case 4:
				InterfaceOptions();
				break;
			case 5:
				Options();
				break;
			case 7:
				Appearance(p);
				break;
			default:
				Diagnostics();
				break;
			}
		}
		catch (Exception ex) when (!(ex is ExitGUIException))
		{
			s.ReportFlow("menu", ex.Message);
			s.Status = LocalText.UserError(ex.Message);
			DisposeEditor();
			Label(s.Status);
		}
		GUILayout.Space(12f);
		GUILayout.EndScrollView();
		nav.ScrollArea = false;
		if (Event.current.type == EventType.Repaint)
		{
			nav.SetViewport(GUILayoutUtility.GetLastRect());
		}
	}

	private void Back()
	{
		NativeMenuAudio.Play(MenuSound.Cancel);
		if (reconnectSeat >= 0)
		{
			CancelReconnect();
			return;
		}
		if (navigation.Pending)
		{
			navigation.Stay();
			return;
		}
		if (tab == 8)
		{
			OpenTab(remotePlayReturnTab);
			return;
		}
		BindingEditor? bindingEditor = editor;
		if (bindingEditor != null && bindingEditor.WaitingAction >= 0)
		{
			editor.CancelListen();
		}
		else if (EditingText)
		{
			GUI.FocusControl(null);
		}
		else if (InspectingEquipment)
		{
			CloseEquipmentInfo();
		}
		else if (choice >= 0)
		{
			choice = -1;
			equipmentPage = 0;
		}
		else if (tab != 0)
		{
			OpenTab(0);
		}
		else
		{
			close();
		}
	}

	private void CancelReconnect()
	{
		reconnectSeat = -1;
		releasedPads.Clear();
	}

	private void ReconnectButton(PlayerSlot p)
	{
		if (reconnectSeat == p.Index)
		{
			Label("Suelta los botones y pulsa uno en el mando que quieres usar.", secondary: true);
			if (MenuArt.Button("Cancelar la reconexión", small))
			{
				CancelReconnect();
			}
		}
		else if (MenuArt.Button("Reconectar pulsando un botón del mando", small))
		{
			CancelReconnect();
			reconnectSeat = p.Index;
			reconnectUntil = Time.unscaledTime + 15f;
			GUI.FocusControl(null);
		}
	}

	private void ReconnectTick()
	{
		PlayerSlot p = s.Slots[reconnectSeat];
		if (!s.Bound || !p.Requested || ((p.Index == 0) ? (!s.Lobby.PrimaryPadDisconnected) : p.Connected) || Time.unscaledTime >= reconnectUntil || !Application.isFocused)
		{
			CancelReconnect();
			return;
		}
		InputDevice pressed = null;
		foreach (InputDevice device in InputManager.Devices)
		{
			if (!device.IsAttached || s.Primary.Actions.Device == device || s.Lobby.Reserved(device, p.Index) || s.Slots.Any((PlayerSlot x) => x.Index > 0 && (x.Requested || x.ExitPending) && x.Device == device))
			{
				continue;
			}
			if (PartyControllers.IsNeutral(device))
			{
				releasedPads.Add(device);
			}
			else if (releasedPads.Contains(device) && device.AnyButtonIsPressed)
			{
				if (pressed != null)
				{
					releasedPads.Clear();
					return;
				}
				pressed = device;
			}
		}
		if (pressed == null)
		{
			return;
		}
		CancelReconnect();
		if (p.Index == 0)
		{
			Safe(() =>
			{
				s.Lobby.SelectPrimary(pressed);
			});
		}
		else
		{
			Safe(() =>
			{
				s.AssignDevice(p.Index, pressed);
			});
		}
	}

	private void Label(string label, bool secondary = false)
	{
		LocalText.LayoutLabel(label, secondary ? muted : text);
	}

	private void Heading(string text)
	{
		LocalText.LayoutLabel(text, title);
		GUILayout.Space(8f);
	}

	private void DrawPending(Rect rect)
	{
		MenuArt.Solid(new Rect(rect.x - 280f, rect.y - 260f, 1200f, 850f), new Color(0.03f, 0.055f, 0.045f, 0.65f));
		MenuArt.Panel(rect, dim: false, ornament: false);
		GUILayout.BeginArea(new Rect(rect.x + 40f, rect.y + 44f, rect.width - 80f, rect.height - 70f));
		LocalText.LayoutLabel("CONTROLES SIN GUARDAR", title);
		GUILayout.Space(12f);
		Label(LocalText.F("El perfil de {0} tiene cambios pendientes. Elige cómo continuar.", s.Settings.Name(selected)));
		GUILayout.Space(12f);
		Label((draftError.Length > 0) ? draftError : (editor?.Status ?? ""), secondary: true);
		GUILayout.Space(12f);
		GUILayout.BeginHorizontal();
		if (MenuArt.Button("Aplicar y continuar", small, selected: false, "dialog:apply"))
		{
			ResolveDraft(() =>
			{
				editor?.Apply();
			});
		}
		if (MenuArt.Button("Descartar cambios", small, selected: false, "dialog:discard"))
		{
			ResolveDraft(DisposeEditor);
		}
		if (MenuArt.Button("Seguir editando", small, selected: false, "dialog:stay"))
		{
			navigation.Stay();
		}
		GUILayout.EndHorizontal();
		GUILayout.EndArea();
	}

	private void ResolveDraft(Action prepare)
	{
		try
		{
			draftError = "";
			navigation.Resolve(prepare);
		}
		catch (Exception ex) when (!(ex is ExitGUIException))
		{
			s.ReportFlow("menu", ex.Message);
			draftError = LocalText.UserError(ex.Message);
			s.Status = draftError;
		}
	}

	private void Player(PlayerSlot p)
	{
		GUILayout.Label(s.Settings.Name(p.Index), title);
		GUILayout.Space(8f);
		if (!s.Bound)
		{
			LobbyPlayer(p);
			return;
		}
		if (p.ExitPending)
		{
			Label("La retirada no ha terminado. Reinténtala antes de reutilizar esta plaza.", secondary: true);
			if (p.Error.Length > 0)
			{
				Label(p.Error);
			}
			if (MenuArt.Button("Reintentar retirada", button))
			{
				Safe(() =>
				{
					s.Leave(p.Index);
				});
			}
			return;
		}
		PartyPanel partyPanel = this;
		string label;
		if (p.Index != 0)
		{
			label = (p.Requested ? (((p.Device == InputDevice.Null) ? LocalText.T("Teclado") : p.DeviceLabel) + " · " + LocalText.T(p.Ready ? "En partida" : "Preparando cuerpo")) : "Plaza disponible");
		}
		else
		{
			label = "Jugador principal";
		}
		partyPanel.Label(label, secondary: true);
		if (!p.Requested && p.Index != 0)
		{
			JoinOptions(p);
			MenuArt.Divider();
		}
		GUILayout.Space(10f);
		GUILayout.BeginHorizontal();
		if (MenuArt.Button("Nombre y colores", small))
		{
			OpenTab(7);
		}
		if (MenuArt.Button("Asignar controles", small))
		{
			OpenTab(1);
		}
		if (MenuArt.Button("Preparar equipo", small))
		{
			OpenTab(2);
		}
		GUILayout.EndHorizontal();
		MenuArt.Divider();
		if ((!p.Requested && p.Index != 0) || (!p.Requested && p.Index != 0))
		{
			return;
		}
		if (p.Data != null)
		{
			string text = LocalText.F("Vida {0} / {1} · Seda {2} / {3}", p.Data.health, p.HealthMaximum, p.Data.silk, p.SilkMaximum);
			ToolCrest crestByName = ToolItemManager.GetCrestByName(p.Data.CurrentCrestID);
			GUILayout.Label(crestByName ? (text + " · " + PlayerEquipment.Name(crestByName)) : text, this.text);
		}
		if (p.Error.Length > 0)
		{
			Label(p.Error);
		}
		if (p.WaitingForExit)
		{
			Label(LocalText.F("Esperando al grupo en la salida · {0} s", s.Transitions.Seconds), secondary: true);
			if (MenuArt.Button("Cancelar mi espera", small))
			{
				Safe(() =>
				{
					s.Transitions.Withdraw(p);
				});
			}
		}
		PlayerSlot owner = s.Inventory.Owner;
		if (owner != null)
		{
			Label(LocalText.F("Inventario nativo de {0}. Su dueño se mantiene hasta cerrar la pantalla.", s.Settings.Name(owner.Index)), secondary: true);
			if (MenuArt.Button("Volver y cerrar el inventario", small))
			{
				s.Inventory.RequestClose();
				CloseFromGui();
			}
		}
		if (p.Down)
		{
			PartyPanel partyPanel2 = this;
			string label2;
			if (s.Recovery.WaitingForRevival(p))
			{
				label2 = "Espera un banco o curación sobrante";
			}
			else
			{
				label2 = (((s.Recovery.Manual && s.Recovery.Fatal(p)) || p.Recovery.Seeking) ? "Esperando suelo seguro junto al grupo. La búsqueda se repite automáticamente." : LocalText.F("Recuperación en {0} s de juego.", Math.Ceiling(p.Recovery.Remaining)));
			}
			partyPanel2.Label(label2, secondary: true);
			if (p.Recovery.Seeking && MenuArt.Button("Volver a buscar suelo seguro", small))
			{
				p.Recovery.Retry();
			}
		}
		PartyTransports transports = s.Transports;
		if (transports != null && transports.Has(p))
		{
			Label("El grupo está viajando en el ascensor.", secondary: true);
		}
		if (s.Rescue.IsGhost(p))
		{
			Label(s.Rescue.SeekingGround(p) ? "El rescate espera suelo seguro. Puedes seguir moviendo el hilo." : "Dirige el rescate hacia un compañero. Al acercarte, aterrizarás junto a él.", secondary: true);
			if (MenuArt.Button("Volver al punto de partida", small))
			{
				Safe(() =>
				{
					s.Rescue.Cancel(p);
				});
			}
		}
		if (p.Actions != null)
		{
			string text2 = LocalText.Binding(s.Rescue.BindingHint(p));
			Label(LocalText.F("Mantén {0} para iniciar un rescate. Dirige el vuelo hacia un compañero para aterrizar cerca; suelta y pulsa de nuevo para elegir al más cercano.", text2), secondary: true);
		}
		if (p.Index == 0)
		{
			Label("Cualquier jugador puede proponer una salida y abrir su inventario. Cada jugador controla sus conversaciones y tiendas.", secondary: true);
			if (s.Lobby.PrimaryPadDisconnected)
			{
				Label("Mando de P1 desconectado. Puedes jugar con teclado y ratón mientras lo recuperas.", secondary: true);
				ReconnectButton(p);
			}
			if (MenuArt.Button("Mando automático para P1", small, !s.Lobby.PrimaryPinned))
			{
				Safe(() =>
				{
					s.Lobby.SelectPrimary(null);
				});
			}
			if (MenuArt.Button("Solo teclado y ratón para P1", small, s.Lobby.PrimaryPinned && s.Lobby.PrimaryReservation == InputDevice.Null))
			{
				Safe(() =>
				{
					s.Lobby.SelectPrimary(InputDevice.Null);
				});
			}
			{
				foreach (InputDevice device in InputManager.Devices)
				{
					if (device.IsAttached && !s.Lobby.Reserved(device) && !s.Slots.Any((PlayerSlot x) => x.Index > 0 && (x.Requested || x.ExitPending) && x.Device == device) && MenuArt.Button(LocalText.F("Usar mando {0} · {1}", InputManager.Devices.IndexOf(device) + 1, device.Name), small, p.Actions?.Device == device))
					{
						Safe(() =>
						{
							s.Lobby.SelectPrimary(device);
						});
					}
				}
				return;
			}
		}
		if (p.Device != InputDevice.Null)
		{
			Label(p.Connected ? "Puedes reasignar el mando sin retirar al personaje." : "Mando desconectado. Selecciona uno libre para recuperar al personaje.", secondary: true);
			if (!p.Connected)
			{
				ReconnectButton(p);
			}
			foreach (InputDevice device3 in InputManager.Devices)
			{
				InputDevice device2 = device3;
				if (device2.IsAttached && s.Primary.Actions?.Device != device2 && !s.Slots.Any((PlayerSlot x) => (x.Requested || x.ExitPending) && x.Device == device2) && MenuArt.Button(LocalText.F("Usar mando {0} · {1}", InputManager.Devices.IndexOf(device2) + 1, device2.Name), small))
				{
					Safe(() =>
					{
						s.AssignDevice(p.Index, device2);
					});
				}
			}
		}
		GUILayout.Space(14f);
		if (MenuArt.Button(LocalText.F("Retirar a {0}", s.Settings.Name(p.Index)), button))
		{
			Safe(() =>
			{
				s.Leave(p.Index);
			});
		}
	}

	private void DrawRemotePlayHelp()
	{
		Rect rect = GUILayoutUtility.GetRect(0f, 36f, GUILayout.ExpandWidth(expand: true));
		if (MenuArt.Button(new Rect(rect.x, rect.y, 178f, 36f), "Volver", small, selected: false, "remote-play:back"))
		{
			OpenTab(remotePlayReturnTab);
		}
		Heading(Tabs[8]);
		MenuArt.Divider();
		Label("Jugáis hasta ocho en la misma partida y compartís pantalla. Cada persona controla a su Hornet.");
		Label("En el mismo PC, conecta los mandos y pulsa Start en cada uno para uniros.");
		Label("Desde casa, solo el anfitrión instala el juego y el mod. Cuando entren tus amigos, pídeles que pulsen Start en sus mandos.");
		GUILayout.Space(16f);
		Label("Steam");
		Label("Inicia Silksong desde Steam. En los ajustes de Steam, activa Remote Play y la interfaz superpuesta.", secondary: true);
		if (MenuArt.Button("Crear invitación de Steam", small, selected: false, "remote-play:steam"))
		{
			remotePlayStatus = SteamRemoteInvites.CreateGuestInvite() switch
			{
				SteamRemoteInvites.Result.Ready => "Steam ha creado la invitación. Compártela desde su interfaz superpuesta.", 
				SteamRemoteInvites.Result.Rejected => "Steam no ha creado la invitación. Si tu lista de amigos ofrece Remote Play Together, úsalo ahí. Si no aparece, prueba Parsec.", 
				_ => "Abre Silksong desde Steam y comprueba que Mayús + Tab abre su interfaz superpuesta.", 
			};
			GUIUtility.ExitGUI();
		}
		if (remotePlayStatus.Length > 0)
		{
			Label(remotePlayStatus, secondary: true);
		}
		GUILayout.Space(16f);
		Label("Parsec");
		Label("Abre Parsec en el PC anfitrión. Tus amigos se conectan a ese PC con sus mandos.", secondary: true);
		if (MenuArt.Button("Descargar Parsec", small, selected: false, "remote-play:download"))
		{
			Safe(() =>
			{
				Application.OpenURL("https://parsec.app/downloads");
			});
		}
	}

	private void JoinOptions(PlayerSlot p)
	{
		if (s.Bound && s.Lobby.Has(p.Index) && s.Lobby.Get(p.Index).Error.Length > 0)
		{
			Label(s.Lobby.Get(p.Index).Error);
		}
		Label(s.Bound ? "Elige cómo jugar. Tu Hornet aparecerá cuando haya un lugar seguro." : "Elige controles y dispositivo. El grupo se incorporará cuando termine la carga nativa.", secondary: true);
		if (MenuArt.Button("Unirse con teclado y ratón", button))
		{
			Safe(() =>
			{
				if (s.Bound)
				{
					s.Join(p.Index);
				}
				else
				{
					s.Lobby.Select(p.Index);
				}
				controllerMode = false;
				DisposeEditor();
				tab = 1;
				scroll = Vector2.zero;
				GUIUtility.ExitGUI();
			});
		}
		if (MenuArt.Button("Configurar controles antes de unirse", small))
		{
			tab = 1;
			controllerMode = false;
			DisposeEditor();
			GUIUtility.ExitGUI();
		}
		MenuArt.Divider();
		Label("MANDOS DISPONIBLES", secondary: true);
		Label("Pulsa Start en un mando libre para unirte.", secondary: true);
		bool flag = false;
		foreach (InputDevice device2 in InputManager.Devices)
		{
			InputDevice device = device2;
			if (!device.IsAttached || s.Primary.Actions?.Device == device || s.Slots.Any((PlayerSlot x) => (x.Requested || x.ExitPending) && x.Device == device) || s.Lobby.Reserved(device, p.Index) || s.Lobby.PrimaryActions?.Device == device)
			{
				continue;
			}
			flag = true;
			if (!MenuArt.Button(LocalText.F("Mando {0} · {1}", InputManager.Devices.IndexOf(device) + 1, device.Name), button))
			{
				continue;
			}
			Safe(() =>
			{
				if (s.Bound)
				{
					s.Join(p.Index, device);
				}
				else
				{
					s.Lobby.Select(p.Index, device);
				}
			});
		}
		if (!flag)
		{
			Label("Conecta un mando libre para añadirlo a esta plaza.", secondary: true);
		}
	}

	private void Controls(PlayerSlot p)
	{
		Heading("CONTROLES  ·  " + s.Settings.Name(selected));
		if (p.Index == 0)
		{
			Label("P1 usa el perfil del juego. Para cambiarlo, abre sus ajustes de teclado o mando.", secondary: true);
			if (s.Bound)
			{
				DrawControls(LocalControls.Actions(s.Primary.Actions), readOnly: true);
			}
			else
			{
				PrimaryLobbyControls();
			}
			return;
		}
		GUILayout.BeginHorizontal();
		if (MenuArt.Button("Teclado y ratón", small, !controllerMode) && controllerMode)
		{
			Navigate(() =>
			{
				controllerMode = false;
				DisposeEditor();
				GUIUtility.ExitGUI();
			});
		}
		if (MenuArt.Button("Mando", small, controllerMode) && !controllerMode)
		{
			Navigate(() =>
			{
				controllerMode = true;
				DisposeEditor();
				GUIUtility.ExitGUI();
			});
		}
		GUILayout.EndHorizontal();
		if (editor == null)
		{
			editor = new BindingEditor(s, selected, controllerMode);
		}
		if (controllerMode)
		{
			Label(LocalText.F("Mando de captura · {0}", (editor.Draft.Device == InputDevice.Null) ? LocalText.T("Selecciona un mando") : editor.Draft.Device.Name), secondary: true);
			GUILayout.BeginHorizontal();
			foreach (InputDevice device2 in InputManager.Devices)
			{
				InputDevice device = device2;
				if (device.IsAttached && !s.Slots.Any((PlayerSlot x) => x.Index != selected && (x.Requested || x.ExitPending) && x.Device == device) && !s.Lobby.Reserved(device, selected) && s.Lobby.PrimaryActions?.Device != device && MenuArt.Button("Mando " + (InputManager.Devices.IndexOf(device) + 1), small, editor.Draft.Device == device))
				{
					editor.CancelListen();
					editor.Draft.Device = device;
				}
			}
			GUILayout.EndHorizontal();
		}
		Label("Dos asignaciones por acción. Selecciona una casilla, pulsa y suelta el nuevo control. × vacía la acción.", secondary: true);
		Label("El inventario se abre con su tecla propia. Saltar confirma, atacar o curar cancela, esprintar es la acción extra y Needolin la acción especial.", secondary: true);
		GUILayout.Space(10f);
		DrawControls(editor.Actions, readOnly: false);
		MenuArt.Divider();
		Label((editor.Dirty ? "● CAMBIOS SIN APLICAR  ·  " : "") + editor.Status, secondary: true);
		GUILayout.BeginHorizontal();
		if (MenuArt.Button("Aplicar cambios", button))
		{
			Safe(editor.Apply);
		}
		if (MenuArt.Button("Desechar cambios", small))
		{
			Navigate(() =>
			{
				DisposeEditor();
				GUIUtility.ExitGUI();
			});
		}
		if (MenuArt.Button("Perfil base", small))
		{
			Safe(() =>
			{
				editor?.Defaults();
			});
		}
		GUILayout.EndHorizontal();
		GUILayout.BeginHorizontal();
		if (!controllerMode && MenuArt.Button("Buscar teclas libres", small))
		{
			Safe(() =>
			{
				editor?.Free();
			});
		}
		if (s.Bound && MenuArt.Button("Copiar perfil de P1", small))
		{
			Safe(() =>
			{
				editor?.CopyPrimary();
			});
		}
		GUILayout.EndHorizontal();
		if (!controllerMode)
		{
			Toggle(s.Controls.SharedKeyboard, "Permitir teclado y ratón compartidos para pruebas");
			Label("Los controles compartidos mueven a todos sus jugadores a la vez.", secondary: true);
		}
		Toggle(s.Controls.MirrorPrimary, "Testing: other players copy P1's movement and actions");
		Toggle(s.Settings.ShadowScripts, "Scene scripts: each Hornet runs its own copy (off = copy P1's animations)");
		Label("Join P2 (a keyboard seat works without a second controller), then one controller moves both Hornets. Menus stay with P1.", secondary: true);
		Label("Aplica los cambios para guardarlos. Al cambiar de pantalla, perfil o jugador puedes conservarlos, aplicarlos o descartarlos.", secondary: true);
	}

	private void DrawControls(PlayerAction[] actions, bool readOnly)
	{
		int num = (ControlOrder.Length + 1) / 2;
		for (int i = 0; i < num; i++)
		{
			GUILayout.BeginHorizontal();
			for (int j = 0; j < 2; j++)
			{
				int num2 = j * num + i;
				if (num2 >= ControlOrder.Length)
				{
					continue;
				}
				int num3 = ControlOrder[num2];
				ReadOnlyCollection<BindingSource> unfilteredBindings = actions[num3].UnfilteredBindings;
				Rect rect = GUILayoutUtility.GetRect(420f, 43f, GUILayout.ExpandWidth(expand: true));
				float num4 = rect.width * 0.43f;
				float num5 = (rect.width - num4 - 28f) / 2f;
				LocalText.Label(new Rect(rect.x, rect.y, num4, rect.height), LocalControls.Labels[num3], text);
				bool enabled = GUI.enabled;
				GUI.enabled = enabled && !readOnly && (!controllerMode || (editor != null && editor.Draft.Device != InputDevice.Null));
				for (int k = 0; k < 2; k++)
				{
					Rect r = new Rect(rect.x + num4 + (float)k * (num5 + 4f), rect.y + 4f, num5, 34f);
					string label;
					if (!readOnly || num3 != 11)
					{
						label = ((k < unfilteredBindings.Count) ? LocalControls.Display(unfilteredBindings[k], LocalControls.PromptDevice(actions[num3])) : "—");
					}
					else
					{
						label = ((k == 0) ? s.Settings.RescueKey.Value.ToString() : "—");
					}
					BindingEditor? bindingEditor = editor;
					if (MenuArt.KeyCap(r, label, bindingEditor != null && bindingEditor.WaitingAction == num3 && editor.WaitingCell == k, selected: false, "binding:" + num3 + ":" + k))
					{
						editor?.Listen(num3, k);
					}
				}
				if (MenuArt.Button(new Rect(rect.xMax - 20f, rect.y + 8f, 20f, 28f), "×", icon, selected: false, "clear:" + num3))
				{
					editor?.Clear(num3);
				}
				GUI.enabled = enabled;
				if (j == 0)
				{
					GUILayout.Space(20f);
				}
			}
			GUILayout.EndHorizontal();
		}
	}

	private void Toggle(ConfigEntry<bool> value, string label)
	{
		bool flag = MenuArt.Toggle("toggle:" + value.Definition.Section + "." + value.Definition.Key, label, value.Value, text);
		if (flag != value.Value)
		{
			value.Value = flag;
		}
		GUILayout.Space(6f);
	}

	private void Slider(ConfigEntry<float> entry, string label, float min, float max, string suffix = "", float step = 0.01f)
	{
		float num = MenuArt.Slider("slider:" + entry.Definition.Section + "." + entry.Definition.Key, label, entry.Value, min, max, step, suffix, text, muted, small);
		if (float.IsNaN(entry.Value) || float.IsInfinity(entry.Value) || Mathf.Abs(num - entry.Value) > 1E-05f)
		{
			entry.Value = num;
		}
		GUILayout.Space(7f);
	}

	private void CameraOptions()
	{
		Heading("CÁMARA COMPARTIDA");
		Toggle(s.Settings.GroupCamera, "Seguir al grupo");
		Label("Al desactivarlo, el seguimiento nativo vuelve a P1.", secondary: true);
		Toggle(s.Settings.AutomaticZoom, "Alejar para mantener al grupo visible");
		Slider(s.Settings.MaxZoom, "Máximo alejamiento", 1f, 2.2f, "×", 0.05f);
		Slider(s.Settings.CameraSmooth, "Suavizado de seguimiento", 0.08f, 0.6f, " s");
		Slider(s.Settings.CameraStability, "Estabilidad frente a animaciones", 0f, 1f, "", 0.05f);
		Label("Filtra las oscilaciones de animación y evita cambios continuos de zoom. El encuadre acompaña al grupo al cruzar las zonas de cámara.", secondary: true);
		Slider(s.Settings.ComfortZone, "Comfort zone (share of screen players stay inside)", 0.4f, 0.9f, "", 0.05f);
		Label("Lower values zoom out sooner, keeping both Hornets further from the screen edges.", secondary: true);
		Slider(s.Settings.LeaderBias, "Lean toward the player in front", 0f, 1f, "", 0.05f);
		Label("0 frames the exact middle of the group; 1 follows whoever is furthest ahead.", secondary: true);
		Slider(s.Settings.MarginX, "Margen horizontal", 1f, 6f, "", 0.1f);
		Slider(s.Settings.MarginY, "Margen vertical", 1f, 5f, "", 0.1f);
		Label("Respeta los límites de sala y las transiciones. Las zonas de cámara se adaptan para no recortar al grupo.", secondary: true);
		if (MenuArt.Button("Restaurar ajustes de cámara", small))
		{
			s.Settings.ResetCamera();
			s.Camera.Reset();
		}
	}

	private void InterfaceSections()
	{
		GUILayout.BeginHorizontal();
		for (int i = 0; i < InterfaceNames.Length; i++)
		{
			if (MenuArt.Button(InterfaceNames[i], small, interfacePage == i, "interface:section:" + i) && interfacePage != i)
			{
				interfacePage = i;
				scroll = Vector2.zero;
				nav.Prefer("interface:section:" + i);
			}
		}
		GUILayout.EndHorizontal();
	}

	private void InterfaceOptions()
	{
		if (interfacePage == 0)
		{
			Heading("HUD DEL GRUPO");
			Rect rect = GUILayoutUtility.GetRect(200f, 136f, GUILayout.ExpandWidth(expand: true));
			hud.Preview(rect, selected);
			Label("Vista previa · " + s.Settings.Name(selected) + ". P1–P8 comparten el mismo diseño.", secondary: true);
			Toggle(s.Settings.ShowHud, "Mostrar el HUD del grupo");
			Toggle(s.Settings.ShowBadges, "Nombres sobre P1–P8");
			Slider(s.Settings.HudScale, "Tamaño del HUD", 0.7f, 1.4f, "", 0.05f);
			GUILayout.BeginHorizontal();
			if (MenuArt.Button("Arriba, centrado", small, s.Settings.HudAnchor.Value == 0))
			{
				s.Settings.HudAnchor.Value = 0;
			}
			if (MenuArt.Button("Abajo, centrado", small, s.Settings.HudAnchor.Value == 1))
			{
				s.Settings.HudAnchor.Value = 1;
			}
			GUILayout.EndHorizontal();
			Toggle(s.Settings.HudTools, "Herramientas activas y usos restantes");
			Toggle(s.Settings.HudNumbers, "Cantidad de seda bajo el carrete");
			Label("La vida se muestra con máscaras. Las monedas y los avisos de campaña son comunes.", secondary: true);
		}
		else if (interfacePage == 1)
		{
			Heading("IDENTIFICAR A LOS JUGADORES");
			Toggle(s.Settings.ShowBadges, "Nombres sobre P1–P8");
			bool enabled = GUI.enabled;
			GUI.enabled = enabled && s.Settings.ShowBadges.Value;
			Toggle(s.Settings.DetailedBadges, "Añadir vida y seda a los nombres");
			GUI.enabled = enabled;
			Toggle(s.Settings.EdgeMarkers, "Indicar compañeros fuera de cámara");
			Toggle(s.Settings.TintPlayers, "Color propio en la tela de P1–P8");
			Label("Elige nombre, color de tela y color de interfaz en Aspecto de cada jugador.", secondary: true);
			if (MenuArt.Button("Editar aspecto de " + s.Settings.Name(selected), small))
			{
				OpenTab(7);
			}
			Label("El HUD y los nombres se ocultan en los menús y pausas nativos.", secondary: true);
		}
		else
		{
			Heading("AVISOS Y SONIDO");
			Toggle(s.Settings.PartyHints, "Avisos de conexión y ayudas de rescate");
			Toggle(s.Settings.GuestInteractionPrompts, "Avisos de interacción de los invitados");
			Label("Las ayudas aparecen al quedar fuera de cámara y muestran las teclas o botones de cada jugador. Los avisos esperan a que cierres el menú.", secondary: true);
			Toggle(s.Settings.MenuSounds, "Sonidos del juego al manejar F8");
		}
		MenuArt.Divider();
		if (MenuArt.Button("Restaurar ajustes de interfaz", small))
		{
			s.Settings.ResetInterface();
		}
	}

	private void Options()
	{
		Heading("AJUSTES DEL COOPERATIVO");
		DifficultyOptions();
		MenuArt.Divider();
		Label("ILUMINACIÓN", secondary: true);
		if (MenuArt.Button("Una luz ambiental compartida", small, s.Settings.Lighting.Value == 0))
		{
			s.Settings.Lighting.Value = 0;
		}
		if (MenuArt.Button("Repartir intensidad entre las Hornets", small, s.Settings.Lighting.Value == 1))
		{
			s.Settings.Lighting.Value = 1;
		}
		Label("La luz compartida evita sumar el brillo ambiental al juntar personajes. Los efectos de ataques y herramientas se conservan.", secondary: true);
		Label("En grupo se ocultan la capa de oscuridad personal y los efectos de pantalla de estado. Se conservan las animaciones de cada personaje.", secondary: true);
		MenuArt.Divider();
		Toggle(s.Settings.WaitForParty, "Esperar al grupo antes de cambiar de sala");
		Slider(s.Settings.ExitWait, "Espera base de salida", 1f, 10f, " s", 0.5f);
		Slider(s.Settings.ExitExtraWait, "Segundos extra por compañero", 0f, 5f, " s", 0.5f);
		Slider(s.Settings.ExitSpeedBonus, "Velocidad extra por compañero en la misma salida", 0f, 300f, " %", 10f);
		Label("Cuantos más compañeros estén en la misma salida, más rápido avanza la espera.", secondary: true);
		Label("Si todos llegan, el cambio es inmediato. Al agotarse la espera gana el destino con más jugadores; en empate, la primera propuesta. Arriba o abajo para entrar por una puerta.", secondary: true);
		if (s.Transitions.Pending && MenuArt.Button("Cancelar la espera del grupo", small))
		{
			Safe(s.Transitions.WithdrawParty);
		}
		MenuArt.Divider();
		Toggle(s.Settings.PerPlayerRumble, "Vibración independiente por mando");
		Slider(s.Settings.RumbleStrength, "Intensidad de vibración", 0f, 1f, "", 0.05f);
		Label("Respeta las opciones de vibración del juego. Los efectos del entorno se comparten; los de cada Hornet van a su mando.", secondary: true);
		MenuArt.Divider();
		Label("RECUPERACIÓN DE COMPAÑEROS", secondary: true);
		Toggle(s.Settings.ManualRevival, "Revivir solo con banco o curación sobrante");
		if (s.Settings.ManualRevival.Value)
		{
			Label("Al sentarse un compañero, las Hornets caídas reviven junto al banco. Las máscaras que sobran al curarse con seda también sirven para revivirlas.", secondary: true);
		}
		else
		{
			Slider(s.Settings.DeathRecovery, "Espera al perder toda la vida", 1f, 60f, " s", 0.25f);
		}
		Slider(s.Settings.HazardRecovery, "Espera tras caer en un peligro", 0.25f, 2f, " s", 0.05f);
		Slider(s.Settings.RecoveryProtection, "Protección al reaparecer", 0.5f, 3f, " s", 0.05f);
		Label("La espera avanza durante la partida. Si falta suelo seguro, la Hornet espera y vuelve a intentarlo. Pausa, F8 y desconexión conservan su tiempo.", secondary: true);
		Toggle(s.Settings.OffscreenRecovery, "Recuperar jugadores fuera de cámara");
		if (s.Settings.OffscreenRecovery.Value)
		{
			Slider(s.Settings.OffscreenRecoveryDelay, "Tiempo fuera de cámara", 1f, 60f, " s", 1f);
		}
		MenuArt.Divider();
		Toggle(s.Settings.RescueEnabled, "Activar rescate con hilo de seda");
		Label("El rescate consume hasta 3 puntos de seda. También funciona con la reserva vacía.", secondary: true);
		Slider(s.Settings.RescueHold, "Mantener para activar", 0.15f, 1f, " s", 0.05f);
		Slider(s.Settings.RescueCooldown, "Espera entre rescates", 5f, 60f, " s", 1f);
		Slider(s.Settings.RescueSpeed, "Velocidad máxima del hilo", 8f, 32f, "", 0.5f);
		Slider(s.Settings.RescueDuration, "Duración máxima del vuelo", 2f, 8f, " s", 0.25f);
		GUILayout.BeginHorizontal();
		Label("Rescate de P1: " + s.Settings.RescueKey.Value);
		KeyCode[] array = new KeyCode[6]
		{
			KeyCode.F1,
			KeyCode.F2,
			KeyCode.F3,
			KeyCode.F4,
			KeyCode.F6,
			KeyCode.F7
		};
		for (int i = 0; i < array.Length; i++)
		{
			KeyCode keyCode = array[i];
			KeyCode value = keyCode;
			if (MenuArt.Button(keyCode.ToString(), small, s.Settings.RescueKey.Value == keyCode))
			{
				Safe(() =>
				{
					CheckGlobalKey(value);
					s.Settings.RescueKey.Value = value;
				});
			}
		}
		GUILayout.EndHorizontal();
		GUILayout.BeginHorizontal();
		Label("Abrir menú cooperativo");
		array = new KeyCode[4]
		{
			KeyCode.F8,
			KeyCode.F9,
			KeyCode.F10,
			KeyCode.F11
		};
		for (int i = 0; i < array.Length; i++)
		{
			KeyCode keyCode2 = array[i];
			KeyCode value2 = keyCode2;
			if (MenuArt.Button(keyCode2.ToString(), small, s.Settings.MenuKey.Value.MainKey == keyCode2))
			{
				Safe(() =>
				{
					CheckGlobalKey(value2);
					s.Settings.MenuKey.Value = new KeyboardShortcut(value2);
				});
			}
		}
		GUILayout.EndHorizontal();
		Label("Los ajustes se guardan al cerrar F8. Los controles se guardan con Aplicar cambios.", secondary: true);
		if (MenuArt.Button("Restaurar ajustes de rescate", small))
		{
			Safe(() =>
			{
				CheckGlobalKey(KeyCode.F6);
				s.Settings.ResetRescue();
			});
		}
	}

	private void CheckGlobalKey(KeyCode key)
	{
		Key a = LocalControls.NativeKey(key);
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (!playerSlot.Requested || playerSlot.Actions == null)
			{
				continue;
			}
			foreach (PlayerAction action in playerSlot.Actions.Actions)
			{
				foreach (BindingSource unfilteredBinding in action.UnfilteredBindings)
				{
					if (!(unfilteredBinding is KeyBindingSource keyBindingSource))
					{
						continue;
					}
					for (int j = 0; j < keyBindingSource.Control.IncludeCount; j++)
					{
						if (LocalControls.Overlaps(a, keyBindingSource.Control.GetInclude(j)))
						{
							throw new InvalidOperationException("Esa tecla la utiliza " + s.Settings.Name(playerSlot.Index) + ".");
						}
					}
				}
			}
		}
	}

	private void Change(PlayerSlot p, Action action)
	{
		Safe(() =>
		{
			action();
			bool flag = s.TrySave(p);
			Catalog();
			if (flag)
			{
				s.Status = LocalText.F("Equipo de {0} actualizado.", s.Settings.Name(p.Index));
			}
			GUIUtility.ExitGUI();
		});
	}

	private bool EquipmentCard(string id, NativeHudArt.Image? image, string label, string detail, bool selected = false, bool locked = false)
	{
		Rect rect = GUILayoutUtility.GetRect(210f, 64f, GUILayout.ExpandWidth(expand: true));
		bool flag = GUI.enabled && rect.Contains(Event.current.mousePosition);
		Color color = GUI.color;
		try
		{
			Rect r = rect;
			float a;
			if (selected)
			{
				a = 0.85f;
			}
			else
			{
				a = (flag ? 0.65f : 0.32f);
			}
			MenuArt.Solid(r, new Color(0.08f, 0.1f, 0.13f, a));
			Color color2 = (locked ? MenuArt.Muted : PlayerSlot.Colors[this.selected]);
			MenuArt.Solid(new Rect(rect.x + 5f, rect.yMax - 1f, rect.width - 10f, 1f), new Color(color2.r, color2.g, color2.b, selected ? 0.85f : 0.23f));
			PanelNavigation current = PanelNavigation.Current;
			current?.Register(id, rect);
			current?.Hover(id, rect);
			bool flag2 = GUI.Button(rect, new GUIContent("", detail), button);
			if (flag2)
			{
				current?.Mouse(id);
			}
			current?.Mark(id, rect);
			bool num = flag2 | (current?.Activate(id) ?? false);
			if (num)
			{
				NativeMenuAudio.Play(MenuSound.Submit);
			}
			GUI.color = Color.white;
			if (!MenuArt.NativeIcon(new Rect(rect.x + 8f, rect.y + 8f, 43f, 46f), image, locked ? MenuArt.Muted : MenuArt.Paper))
			{
				MenuArt.HudGlyph(new Rect(rect.x + 13f, rect.y + 13f, 32f, 36f), locked ? 1 : 4, MenuArt.Muted);
			}
			MenuArt.LabelFitted(new Rect(rect.x + 59f, rect.y + 5f, rect.width - 67f, 32f), label, text, 12);
			GUI.color = (selected ? color2 : MenuArt.Muted);
			MenuArt.LabelFitted(new Rect(rect.x + 59f, rect.y + 35f, rect.width - 67f, 24f), detail, muted);
			return num;
		}
		finally
		{
			GUI.color = color;
		}
	}

	private void Diagnostics()
	{
		Heading("INFORMES");
		Label("Silksong 8 Player Mod · 0.145.0-preview147 · Steam 1.0.30000", secondary: true);
		Label(diagnostic());
		if (MenuArt.Button("Capturar informe de esta sala", button))
		{
			capture();
		}
		if (MenuArt.Button("Abrir carpeta de informes", small))
		{
			folder();
		}
		Toggle(s.Settings.RecordActivity, "Guardar historial automático de la partida");
		Label("Incluye acciones, cambios de sala y estado, vida, seda, rescates, menús y errores. El informe incorpora los registros recientes de P1–P8.", secondary: true);
		Label("Historial limitado: 8192 registros recientes y dos archivos rotativos de hasta 8 MiB. No es una repetición completa; no lee teclas de otras aplicaciones.", secondary: true);
		Label("Si el juego se cierra, conserva LogOutput.log y los archivos Local8-activity de esta carpeta.", secondary: true);
		MenuArt.Divider();
		Label(s.Compatibility.Status, secondary: true);
		Label("La comprobación de la iluminación y de este menú requiere una prueba dentro del juego.", secondary: true);
	}
}
