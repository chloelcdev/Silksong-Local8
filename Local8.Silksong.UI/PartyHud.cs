using System;
using System.Collections.Generic;
using InControl;
using Local8.Silksong.Core;
using Local8.Silksong.Native;
using UnityEngine;

namespace Local8.Silksong.UI;

internal sealed class PartyHud
{
	private sealed class View
	{
		internal string Name = "";

		internal string Silk = "";

		internal string State = "";

		internal string Overflow = "";

		internal int Current;

		internal int Maximum;

		internal int Blue;

		internal int Poison;

		internal int SilkValue;

		internal int SilkMax;

		internal long Generation;

		internal bool Ready;

		internal bool Broken;

		internal bool Cursed;

		internal bool Infested;

		internal bool Cold;

		internal bool CanBind;

		internal bool BindLocked;

		internal bool Blocking;

		internal float HurtUntil;

		internal float HealUntil;

		internal float BindCost;

		internal readonly SilkHudPulse SilkPulse = new SilkHudPulse();

		internal readonly NativeHudArt.Image?[] Tools = new NativeHudArt.Image[4];

		internal readonly string[] Amounts = new string[4] { "", "", "", "" };

		internal readonly bool[] Empty = new bool[4];

		internal int ToolCount;
	}

	private readonly LocalSession s;

	private readonly DisplayPresentation display;

	private readonly PartyGuidance guidance;

	private readonly View[] views = new View[8];

	private GUIStyle? name;

	private GUIStyle? small;

	private GUIStyle? tiny;

	private GUIStyle? inventoryLabel;

	private float next;

	private float retryAt;

	private bool failed;

	private string inventoryLine = "";

	internal PartyHud(LocalSession session, DisplayPresentation display)
	{
		s = session;
		this.display = display;
		guidance = new PartyGuidance(session);
		for (int i = 0; i < 8; i++)
		{
			views[i] = new View();
		}
	}

	internal void InvalidatePresentation()
	{
		display.ResetHud();
		s.HudArt.InvalidatePresentation();
		failed = false;
		next = 0f;
	}

	internal void Refresh()
	{
		try
		{
			guidance.Tick();
			if (failed && Time.unscaledTime >= retryAt)
			{
				failed = false;
			}
			s.HudArt.Tick();
			if (failed || !s.HudArt.Visible || !display.HudPaintedRecently(Time.frameCount))
			{
				s.HudArt.SetPresentation(ready: false);
			}
			if (!s.Bound || Time.unscaledTime < next)
			{
				return;
			}
			next = Time.unscaledTime + 0.1f;
			PlayerSlot owner = s.Inventory.Owner;
			if (owner != null)
			{
				bool controller = owner.Actions.Device != InputDevice.Null && owner.Actions.Device != null;
				inventoryLine = LocalText.F("Inventario · {0} · {1}: confirmar · {2}: volver", s.Settings.Name(owner.Index), LocalText.Binding(LocalControls.Hint(owner.Actions.Jump, controller)), LocalText.Binding(LocalControls.Hint(owner.Actions.Attack, controller)));
			}
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				View view = views[playerSlot.Index];
				try
				{
					RefreshPlayer(playerSlot, view);
				}
				catch (Exception ex)
				{
					view.ToolCount = 0;
					s.HudArt.LastError = "P" + (playerSlot.Index + 1) + " HUD: " + ex.GetBaseException().Message;
				}
			}
		}
		catch (Exception ex2)
		{
			failed = true;
			retryAt = Time.unscaledTime + 3f;
			s.HudArt.LastError = "Party HUD: " + ex2.GetBaseException().Message;
			s.HudArt.SetPresentation(ready: false);
		}
	}

	private void RefreshPlayer(PlayerSlot p, View v)
	{
		if (!p.Requested)
		{
			v.Ready = (v.Infested = (v.Cold = false));
			v.SilkPulse.Reset();
			return;
		}
		v.Name = s.Settings.Name(p.Index);
		v.Ready = p.Ready;
		v.Infested = p.Ready && (bool)p.Hero && p.Hero.cState.isMaggoted;
		v.Cold = p.Ready && (bool)p.Hero && p.Data != null && PartyFrost.Amount(p) > (p.Data.hasDoubleJump ? 0.035f : 0f);
		int current = v.Current;
		int blue = v.Blue;
		int maximum = v.Maximum;
		int silkValue = v.SilkValue;
		int silkMax = v.SilkMax;
		v.Current = Math.Max(0, p.Data?.health ?? 0);
		v.Maximum = Math.Max(1, p.HealthMaximum);
		v.Blue = Math.Max(0, p.Data?.healthBlue ?? 0);
		v.Poison = (p.Hero ? Math.Max(0, p.Hero.PoisonHealthCount) : 0);
		if (v.Generation == p.Handle.Generation && p.Ready)
		{
			if (v.Current < current || v.Blue < blue)
			{
				v.HurtUntil = Time.unscaledTime + 0.4f;
			}
			else if (v.Current > current || v.Blue > blue)
			{
				v.HealUntil = Time.unscaledTime + 0.35f;
			}
		}
		else
		{
			v.Generation = p.Handle.Generation;
			v.HurtUntil = (v.HealUntil = 0f);
		}
		int num = (int)Math.Ceiling(p.Rescue.Remaining(Time.unscaledTime));
		bool flag = false;
		if (p.Alive && s.Camera.TryView(out var min, out var max))
		{
			Vector3 position = p.Hero.transform.position;
			flag = position.x < min.x || position.x > max.x || position.y < min.y || position.y > max.y;
		}
		ref string state = ref v.State;
		string value;
		if (p.Error.Length > 0)
		{
			value = "Revisar F8";
		}
		else if (p.Connected)
		{
			if (p.Down)
			{
				if (s.Recovery.WaitingForRevival(p))
				{
					value = "Espera un banco o curación sobrante";
				}
				else
				{
					value = (((s.Recovery.Manual && s.Recovery.Fatal(p)) || p.Recovery.Seeking) ? "Buscando suelo" : ("Vuelve en " + (int)Math.Ceiling(p.Recovery.Remaining) + " s"));
				}
			}
			else if (p.Ready)
			{
				if (p.WaitingForExit)
				{
					value = "En la salida";
				}
				else if (s.Rescue.SeekingGround(p))
				{
					value = "Buscando suelo";
				}
				else if (s.Rescue.IsGhost(p))
				{
					value = "En rescate";
				}
				else if (flag)
				{
					value = "Fuera de cámara";
				}
				else
				{
					value = ((num > 0) ? ("Rescate " + num + " s") : "");
				}
			}
			else
			{
				value = "Preparando";
			}
		}
		else
		{
			value = "Sin conexión";
		}
		Assign(ref state, value);
		if (!s.Settings.EdgeMarkers.Value)
		{
			int? num2 = s.Rescue.OffscreenWarning(p);
			if (num2.HasValue)
			{
				int valueOrDefault = num2.GetValueOrDefault();
				Assign(ref v.State, (valueOrDefault > 0) ? LocalText.F("Rescate en {0} s", valueOrDefault) : "Buscando suelo");
			}
		}
		bool flag2 = s.FleaGames?.Eliminated(p) ?? false;
		if (flag2)
		{
			Assign(ref v.State, "Eliminado");
		}
		v.Blocking = flag2 || (!s.Settings.EdgeMarkers.Value && s.Rescue.OffscreenWarning(p).HasValue) || p.Error.Length > 0 || !p.Connected || p.Down || !p.Ready || p.WaitingForExit || s.Rescue.IsGhost(p);
		if (!p.Ready || p.Data == null)
		{
			return;
		}
		using (s.Context.Enter(p))
		{
			v.Maximum = Math.Max(1, p.Data.CurrentMaxHealth);
			SilkHudState silkHudState = new SilkHudState(p.Data.silk, p.Data.CurrentSilkMax, p.Data.IsSilkSpoolBroken, p.Data.UnlockSilkFinalCutscene, p.Data.IsAnyCursed, SilkSpool.BindCost);
			v.SilkValue = silkHudState.Value;
			v.SilkMax = silkHudState.Maximum;
			v.SilkPulse.Observe(p.Handle.Generation, silkHudState.Value, silkHudState.Maximum, Time.unscaledTime);
			v.Broken = silkHudState.Broken;
			v.Cursed = silkHudState.Cursed;
			v.BindCost = silkHudState.BindCost;
			v.BindLocked = silkHudState.BindLocked;
			v.CanBind = silkHudState.CanBind;
			if (p.Index == 0)
			{
				s.HudArt.RefreshPrimarySilk(silkHudState.Mode);
			}
			if (silkValue != v.SilkValue || silkMax != v.SilkMax || v.Silk.Length == 0)
			{
				v.Silk = v.SilkValue + " / " + v.SilkMax;
			}
			if (maximum != v.Maximum || blue != v.Blue)
			{
				int num3 = (int)Math.Min(2147483647L, (long)v.Maximum + (long)v.Blue);
				v.Overflow = ((num3 > 20) ? ("+" + (num3 - 20)) : "");
			}
			try
			{
				ReadTools(p, v, ToolItemManager.GetCrestByName(p.Data.CurrentCrestID));
			}
			catch (Exception ex)
			{
				v.ToolCount = 0;
				s.HudArt.LastError = "P" + (p.Index + 1) + " HUD equipment: " + ex.GetBaseException().Message;
			}
		}
	}

	private static void Assign(ref string target, string value)
	{
		if (!string.Equals(target, value, StringComparison.Ordinal))
		{
			target = value;
		}
	}

	private void ReadTools(PlayerSlot p, View v, ToolCrest? crest)
	{
		v.ToolCount = 0;
		if (!crest || !s.Settings.HudTools.Value)
		{
			return;
		}
		List<ToolCrestsData.SlotData> slots = p.Data.ToolEquips.GetData(crest.name).Slots;
		if (slots == null)
		{
			return;
		}
		for (int i = 0; i < crest.Slots.Length && i < slots.Count; i++)
		{
			if (v.ToolCount >= 4)
			{
				break;
			}
			if (!PlayerEquipment.SlotUnlocked(p, crest, i) || string.IsNullOrEmpty(slots[i].EquippedTool))
			{
				continue;
			}
			ToolItemType type = crest.Slots[i].Type;
			if (type != ToolItemType.Red && type != ToolItemType.Skill)
			{
				continue;
			}
			ToolItem toolByName = ToolItemManager.GetToolByName(slots[i].EquippedTool);
			if ((bool)toolByName)
			{
				int num = v.ToolCount++;
				Sprite sprite = toolByName.HudSpriteModified;
				if (!sprite)
				{
					sprite = toolByName.InventorySpriteModified;
				}
				v.Tools[num] = s.HudArt.Request(sprite);
				bool flag = toolByName.Type != ToolItemType.Skill;
				int num2 = (flag ? p.Data.GetToolData(toolByName.name).AmountLeft : 0);
				v.Empty[num] = ((!flag) ? (p.Data.silk < p.Data.SilkSkillCost) : (toolByName.IsEmpty && !toolByName.UsableWhenEmpty));
				Assign(ref v.Amounts[num], flag ? num2.ToString() : "");
			}
		}
	}

	private void Styles()
	{
		if (name == null)
		{
			name = MenuArt.LabelStyle(15, TextAnchor.MiddleCenter);
		}
		if (small == null)
		{
			small = MenuArt.LabelStyle(12, TextAnchor.MiddleCenter);
		}
		if (tiny == null)
		{
			tiny = MenuArt.LabelStyle(11, TextAnchor.MiddleCenter);
		}
		name.wordWrap = false;
		name.clipping = TextClipping.Clip;
		Font font = MenuArt.Font;
		GUIStyle? gUIStyle = name;
		GUIStyle? gUIStyle2 = small;
		Font font2 = (tiny.font = font);
		Font font4 = (gUIStyle2.font = font2);
		gUIStyle.font = font4;
	}

	internal void Preview(Rect rect, int player)
	{
		if (Event.current.type != EventType.Repaint || player < 0 || player >= views.Length)
		{
			return;
		}
		Styles();
		MenuArt.Solid(rect, new Color(0.018f, 0.026f, 0.036f, 0.9f));
		Matrix4x4 matrix = GUI.matrix;
		Color color = GUI.color;
		try
		{
			View view = views[player];
			if (!s.Bound || !view.Ready)
			{
				GUI.color = MenuArt.Muted;
				LocalText.Label(new Rect(rect.x + 20f, rect.y + 20f, rect.width - 40f, rect.height - 40f), "La vista previa mostrará los recursos y el equipo de esta Hornet cuando esté en partida.", name);
				return;
			}
			float num = s.Settings.HudScale.Value;
			if (float.IsNaN(num) || float.IsInfinity(num))
			{
				num = 1f;
			}
			float num2 = Mathf.Min(Mathf.Clamp(num, 0.7f, 1.4f), Mathf.Min((rect.width - 24f) / 236f, (rect.height - 14f) / 118f));
			GUIUtility.ScaleAroundPivot(Vector2.one * num2, rect.center);
			DrawPlayer(view, new Rect(rect.center.x - 118f, rect.center.y - 59f, 236f, 118f), PlayerSlot.Colors[player]);
		}
		finally
		{
			GUI.matrix = matrix;
			GUI.color = color;
		}
	}

	internal void Draw()
	{
		if (!display.Drawable || Event.current.type != EventType.Repaint)
		{
			return;
		}
		Matrix4x4 matrix = GUI.matrix;
		Color color = GUI.color;
		try
		{
			guidance.Draw();
			if (!s.PanelOpen && s.Inventory.NativePaneVisible)
			{
				PlayerSlot owner = s.Inventory.Owner;
				if (owner != null)
				{
					DrawInventory(owner);
				}
			}
			if (s.PresentationAllowed && !s.PanelOpen && (s.Transitions.Pending || s.Transitions.ShowExitRetry))
			{
				DrawExit();
			}
			if (failed || !s.HudArt.Visible)
			{
				return;
			}
			int num = 0;
			PlayerSlot[] slots = s.Slots;
			for (int i = 0; i < slots.Length; i++)
			{
				if (slots[i].Requested)
				{
					num++;
				}
			}
			HudLayout hudLayout = HudLayout.Fit(Screen.width, Screen.height, num, s.Settings.HudScale.Value, s.Settings.HudAnchor.Value, 1);
			if (hudLayout.Scale <= 0.0 || num < 2 || !views[0].Ready)
			{
				s.HudArt.SetPresentation(ready: false);
				return;
			}
			Styles();
			GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, Vector3.one * (float)hudLayout.Scale);
			int num2 = 0;
			slots = s.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				if (playerSlot.Requested)
				{
					DrawPlayer(views[playerSlot.Index], new Rect((float)hudLayout.X(num2), (float)hudLayout.Y(num2), 236f, 118f), PlayerSlot.Colors[playerSlot.Index]);
					num2++;
				}
			}
			display.HudPainted(Time.frameCount);
			s.HudArt.SetPresentation(ready: true);
		}
		catch (Exception ex)
		{
			failed = true;
			retryAt = Time.unscaledTime + 3f;
			display.ResetHud();
			s.HudArt.LastError = "Party HUD drawing: " + ex.GetBaseException().Message;
			s.HudArt.SetPresentation(ready: false);
		}
		finally
		{
			GUI.matrix = matrix;
			GUI.color = color;
		}
	}

	private void DrawPlayer(View v, Rect r, Color accent)
	{
		Color paper = MenuArt.Paper;
		Color color = new Color(0.43f, 0.49f, 0.57f);
		Color color2 = new Color(0.45f, 0.76f, 1f);
		GUI.color = (v.Cold ? Color.Lerp(accent, color2, 0.7f) : accent);
		MenuArt.LabelFitted(new Rect(r.x + 8f, r.y, r.width - 16f, 18f), v.Name, name, 11, localize: false);
		if (!v.Ready)
		{
			GUI.color = MenuArt.Muted;
			LocalText.Label(new Rect(r.x + 8f, r.y + 36f, r.width - 16f, 38f), (v.State.Length > 0) ? v.State : "Preparando", small);
			return;
		}
		bool flag = Time.unscaledTime < v.HurtUntil;
		bool flag2 = Time.unscaledTime < v.HealUntil;
		int num = Math.Min(20, v.Maximum);
		int num2 = Math.Min(20 - num, v.Blue);
		int num3 = num + num2;
		int num4 = HudLayout.MaskColumns(num, num2);
		for (int i = 0; i < num3; i++)
		{
			bool flag3 = i >= num;
			bool flag4 = flag3 || i < v.Current;
			Color color3;
			if (flag3)
			{
				color3 = ((i - num < v.Poison) ? new Color(0.77f, 0.51f, 0.91f) : color2);
			}
			else
			{
				color3 = (flag4 ? paper : color);
			}
			if (flag & flag4)
			{
				color3 = Color.Lerp(color3, new Color(1f, 0.43f, 0.45f), 0.52f);
			}
			if (flag2 & flag4)
			{
				color3 = Color.Lerp(color3, new Color(0.65f, 1f, 0.83f), 0.4f);
			}
			int num5 = i / num4;
			float num6 = (float)HudLayout.CenteredRow(Math.Min(num4, num3 - num5 * num4), 22.0, 23.0, r.width);
			Rect rect = new Rect(r.x + num6 + (float)(i % num4) * 22f, r.y + (float)((num3 > num4) ? 19 : 29) + (float)(num5 * 20), 23f, (num3 > num4) ? 18 : 22);
			NativeHudArt.Image image;
			if (flag3)
			{
				image = s.HudArt.Blue;
			}
			else
			{
				image = (flag4 ? s.HudArt.Full : s.HudArt.Empty);
			}
			if (!MenuArt.NativeIcon(rect, image, color3))
			{
				MenuArt.HudGlyph(rect, flag3 ? 2 : ((!flag4) ? 1 : 0), color3);
			}
		}
		if (v.Overflow.Length > 0)
		{
			GUI.color = color2;
			LocalText.Label(new Rect(r.x + 207f, r.y + 42f, 29f, 17f), v.Overflow, tiny);
		}
		DrawSilk(v, r, paper, accent, color);
		if (v.Blocking)
		{
			GUI.color = accent;
			LocalText.Label(new Rect(r.x + 8f, r.y + 94f, r.width - 16f, 22f), v.State, small);
		}
		else
		{
			if (!s.Settings.HudTools.Value)
			{
				return;
			}
			float num7 = Math.Max(0, v.ToolCount - 1) * 8;
			for (int j = 0; j < v.ToolCount; j++)
			{
				num7 += (float)((v.Amounts[j].Length > 0) ? 40 : 24);
			}
			float num8 = r.center.x - num7 * 0.5f;
			for (int k = 0; k < v.ToolCount; k++)
			{
				Rect rect2 = new Rect(num8, r.y + 94f, 24f, 22f);
				Color color4 = (v.Empty[k] ? new Color(0.4f, 0.42f, 0.47f) : paper);
				if (!MenuArt.NativeIcon(rect2, v.Tools[k], color4))
				{
					MenuArt.HudGlyph(new Rect(rect2.x + 4f, rect2.y + 4f, 16f, 16f), 7, color4);
				}
				GUI.color = color4;
				if (v.Amounts[k].Length > 0)
				{
					MenuArt.LabelFitted(new Rect(rect2.x + 21f, rect2.y + 3f, 19f, 19f), v.Amounts[k], tiny);
				}
				num8 += (float)(((v.Amounts[k].Length > 0) ? 40 : 24) + 8);
			}
		}
	}

	private void DrawSilk(View v, Rect r, Color paper, Color accent, Color muted)
	{
		Color color;
		if (v.Infested)
		{
			color = new Color(0.84f, 0.77f, 0.29f);
		}
		else if (v.Cursed)
		{
			color = new Color(0.73f, 0.55f, 0.88f);
		}
		else if (v.Broken)
		{
			color = new Color(0.72f, 0.38f, 0.49f);
		}
		else
		{
			color = (v.CanBind ? paper : Color.Lerp(paper, accent, 0.16f));
		}
		int num = Math.Min(18, Math.Max(1, v.SilkMax));
		float num2 = 172f / (float)num;
		DrawSilkEnd(r.x + 32f - 5f, r.y + 68f, 1, muted);
		DrawSilkEnd(r.x + 32f + 172f + 5f, r.y + 68f, -1, muted);
		double num3 = HudLayout.Ratio(v.SilkValue, v.SilkMax);
		float unscaledTime = Time.unscaledTime;
		Color tint = new Color(muted.r, muted.g, muted.b, 0.38f);
		Color b = Color.Lerp(Color.Lerp(paper, accent, 0.42f), Color.white, 0.45f);
		for (int i = 0; i < num; i++)
		{
			Rect rect = new Rect(r.x + 32f + (float)i * num2, r.y + 60f, Math.Min(12f, num2 + 1f), 16f);
			float a = Mathf.Clamp01((float)(num3 * (double)num - (double)i));
			float num4 = v.SilkPulse.Brightness(i, unscaledTime);
			MenuArt.HudGlyph(rect, 7, tint);
			float num5 = Mathf.Max(a, num4 * 0.9f);
			if (!(num5 <= 0f))
			{
				Color tint2 = Color.Lerp(color, b, num4);
				tint2.a = num5;
				MenuArt.HudGlyph(rect, 7, tint2);
			}
		}
		float num6 = ((v.SilkMax <= 0) ? 0f : Mathf.Clamp01(v.BindCost / (float)v.SilkMax));
		if (!v.BindLocked)
		{
			MenuArt.Solid(new Rect(r.x + 32f + num6 * 172f - 1f, r.y + 61f, 1f, 13f), v.CanBind ? paper : new Color(0.53f, 0.58f, 0.63f, 0.55f));
		}
		GUI.color = MenuArt.Muted;
		if (v.Infested)
		{
			GUI.color = color;
			LocalText.Label(new Rect(r.x + 16f, r.y + 77f, r.width - 32f, 15f), s.Settings.HudNumbers.Value ? LocalText.F("Infestación · {0}", v.Silk) : "Infestación", tiny);
		}
		else if (v.Cold)
		{
			GUI.color = new Color(0.45f, 0.76f, 1f);
			LocalText.Label(new Rect(r.x + 16f, r.y + 77f, r.width - 32f, 15f), s.Settings.HudNumbers.Value ? LocalText.F("Frío · {0}", v.Silk) : "Frío", tiny);
		}
		else if (s.Settings.HudNumbers.Value)
		{
			LocalText.Label(new Rect(r.x + 16f, r.y + 77f, r.width - 32f, 15f), v.Silk, tiny);
		}
		else if (v.BindLocked)
		{
			GUI.color = color;
			LocalText.Label(new Rect(r.x + 16f, r.y + 77f, r.width - 32f, 15f), "Sin curación", tiny);
		}
	}

	private static void DrawSilkEnd(float x, float y, int inward, Color color)
	{
		Color color2 = new Color(color.r, color.g, color.b, color.a * 0.7f);
		MenuArt.Solid(new Rect((inward > 0) ? (x + 1f) : (x - 6f), y - 0.55f, 5f, 1.1f), color2);
		MenuArt.Solid(new Rect(x - 3f, y - 1f, 6f, 2f), color2);
		MenuArt.Solid(new Rect(x - 2f, y - 2f, 4f, 1f), color2);
		MenuArt.Solid(new Rect(x - 2f, y + 1f, 4f, 1f), color2);
		MenuArt.Solid(new Rect(x - 1f, y - 3f, 2f, 1f), color2);
		MenuArt.Solid(new Rect(x - 1f, y + 2f, 2f, 1f), color2);
	}

	private void DrawExit()
	{
		if (Event.current.type != EventType.Repaint)
		{
			return;
		}
		Styles();
		Color color = GUI.color;
		Matrix4x4 matrix = GUI.matrix;
		float num = Mathf.Min((float)Screen.width / 1280f, (float)Screen.height / 720f);
		if (num <= 0f)
		{
			return;
		}
		float num2 = (float)Screen.width / num - 222f - 23f;
		float num3 = ((s.Settings.HudAnchor.Value == 1) ? 24f : ((float)Screen.height / num - 70f - 28f));
		try
		{
			GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, Vector3.one * num);
			MenuArt.HudGlyph(new Rect(num2 - 8f, num3 - 5f, 238f, 80f), 9, new Color(1f, 1f, 1f, 0.65f));
			MenuArt.Prepare();
			MenuArt.Ornament(new Rect(num2 + 23f, num3, 176f, 24f));
			GUI.color = MenuArt.Paper;
			string text;
			if (s.Transitions.Pending)
			{
				text = (s.Transitions.WaitBlocked ? "SALIDA EN PAUSA" : LocalText.F("ESPERANDO · {0} / {1}", s.Transitions.Waiting, s.Count));
			}
			else
			{
				text = "SALIDA LIBERADA";
			}
			LocalText.Label(new Rect(num2, num3 + 22f, 222f, 24f), text, small);
			if (s.Transitions.Pending)
			{
				Rect r = new Rect(num2 + 28f, num3 + 53f, 166f, 2f);
				MenuArt.Solid(r, new Color(0.53f, 0.57f, 0.61f, 0.55f));
				r.width *= s.Transitions.Progress;
				MenuArt.Solid(r, MenuArt.Paper);
			}
			else
			{
				LocalText.Label(new Rect(num2, num3 + 43f, 222f, 21f), "Vuelve a intentar la salida", small);
			}
		}
		finally
		{
			GUI.color = color;
			GUI.matrix = matrix;
		}
	}

	private void DrawInventory(PlayerSlot p)
	{
		if (inventoryLabel == null)
		{
			inventoryLabel = MenuArt.LabelStyle(14, TextAnchor.MiddleCenter);
		}
		Color color = GUI.color;
		float num = Mathf.Min(640, Screen.width - 32);
		float num2 = ((float)Screen.width - num) * 0.5f;
		try
		{
			MenuArt.Solid(new Rect(num2, 12f, num, 32f), new Color(0.012f, 0.019f, 0.026f, 0.88f));
			GUI.color = PlayerSlot.Colors[p.Index];
			LocalText.Label(new Rect(num2 + 8f, 15f, num - 16f, 26f), inventoryLine, inventoryLabel);
		}
		finally
		{
			GUI.color = color;
		}
	}
}
