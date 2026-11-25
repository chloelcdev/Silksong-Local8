using System;
using Local8.Silksong.Core;
using Local8.Silksong.Native;
using UnityEngine;

namespace Local8.Silksong.UI;

internal sealed class PartyGuidance
{
	private readonly LocalSession s;

	private readonly PartyNotices notices = new PartyNotices();

	private readonly PartyMarkerLayout layout = new PartyMarkerLayout();

	private readonly RescueHintEpisode[] hints = new RescueHintEpisode[8];

	private readonly string[] names = new string[8];

	private readonly string[] details = new string[8];

	private readonly GUIContent[] content = new GUIContent[8];

	private readonly Vector3[] points = new Vector3[8];

	private readonly bool[] projected = new bool[8];

	private readonly bool[] outside = new bool[8];

	private GUIStyle? name;

	private GUIStyle? detail;

	private GUIStyle? message;

	private GUIStyle? help;

	private Rect viewport;

	private float nextLabels;

	private float retryAt;

	private bool bound;

	private int hint = -1;

	private int hintCursor;

	private string hintLine = "";

	private string hintDetail = "";

	private string noticeLine = "";

	private string noticeDetail = "";

	internal PartyGuidance(LocalSession session)
	{
		s = session;
		for (int i = 0; i < 8; i++)
		{
			hints[i] = new RescueHintEpisode();
			names[i] = (details[i] = "");
			content[i] = new GUIContent();
		}
	}

	internal void Tick()
	{
		if (Time.unscaledTime < retryAt)
		{
			return;
		}
		try
		{
			if (!s.Bound)
			{
				if (bound)
				{
					Clear();
				}
				return;
			}
			bound = true;
			bool flag = s.HudArt.CanPresent && !s.Transitions.Pending;
			float unscaledDeltaTime = Time.unscaledDeltaTime;
			int num = (int)(notices.Active ? (notices.Current.Slot * 4 + notices.Current.Kind) : ((PartyNoticeKind)(-1)));
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				notices.Observe(playerSlot.Index, playerSlot.Requested, playerSlot.Ready, playerSlot.Connected);
			}
			if (!s.Settings.PartyHints.Value)
			{
				notices.Dismiss();
				RescueHintEpisode[] array = hints;
				for (int i = 0; i < array.Length; i++)
				{
					array[i].Clear();
				}
				hint = -1;
			}
			else
			{
				notices.Advance(unscaledDeltaTime, flag);
			}
			if (num != (int)(notices.Active ? (notices.Current.Slot * 4 + notices.Current.Kind) : ((PartyNoticeKind)(-1))))
			{
				nextLabels = 0f;
			}
			GameCameras silentInstance = GameCameras.SilentInstance;
			Camera camera = (silentInstance ? silentInstance.mainCamera : null);
			Array.Clear(projected, 0, 8);
			Array.Clear(outside, 0, 8);
			if ((bool)camera)
			{
				Rect pixelRect = camera.pixelRect;
				viewport = new Rect(pixelRect.x, (float)Screen.height - pixelRect.yMax, pixelRect.width, pixelRect.height);
				if (flag)
				{
					slots = s.Slots;
					foreach (PlayerSlot playerSlot2 in slots)
					{
						if (playerSlot2.Requested && playerSlot2.Alive && playerSlot2.Connected && !playerSlot2.WaitingForExit && !s.Rescue.IsGhost(playerSlot2))
						{
							Vector3 position = playerSlot2.Hero.transform.position;
							Vector3 vector = camera.WorldToScreenPoint(position);
							Vector3 vector2 = camera.WorldToScreenPoint(position + Vector3.up * 2f);
							if (!(vector.z <= 0f) && PartyMath.Finite(vector2.x) && PartyMath.Finite(vector2.y))
							{
								points[playerSlot2.Index] = new Vector3(vector2.x, (float)Screen.height - vector2.y, vector2.z);
								projected[playerSlot2.Index] = true;
								outside[playerSlot2.Index] = !pixelRect.Contains(new Vector2(vector.x, vector.y));
							}
						}
					}
				}
			}
			else
			{
				viewport = default;
			}
			if (s.Settings.PartyHints.Value)
			{
				slots = s.Slots;
				foreach (PlayerSlot playerSlot3 in slots)
				{
					if (!playerSlot3.Requested)
					{
						hints[playerSlot3.Index].Clear();
						continue;
					}
					bool eligible = flag && outside[playerSlot3.Index] && projected[playerSlot3.Index] && s.Rescue.CanStart(playerSlot3) && playerSlot3.Rescue.Remaining(Time.unscaledTime) <= 0.0;
					hints[playerSlot3.Index].Observe(playerSlot3.Handle, outside[playerSlot3.Index], eligible, flag, unscaledDeltaTime);
				}
			}
			int num2 = hint;
			if (hint < 0 || !hints[hint].Active)
			{
				if (hint >= 0)
				{
					hintCursor = (hint + 1) % 8;
				}
				hint = -1;
				for (int j = 0; j < 8; j++)
				{
					int num3 = (hintCursor + j) % 8;
					if (hints[num3].Active)
					{
						hint = num3;
						break;
					}
				}
			}
			if (num2 != hint)
			{
				nextLabels = 0f;
			}
			if (flag && hint >= 0 && !notices.Active)
			{
				hints[hint].Present(unscaledDeltaTime);
			}
			if (Time.unscaledTime >= nextLabels)
			{
				nextLabels = Time.unscaledTime + 0.15f;
				slots = s.Slots;
				foreach (PlayerSlot playerSlot4 in slots)
				{
					names[playerSlot4.Index] = s.Settings.Name(playerSlot4.Index);
					details[playerSlot4.Index] = LocalText.F("Vida {0} / {1} · Seda {2} / {3}", Math.Max(0, playerSlot4.Data?.health ?? 0), Math.Max(1, playerSlot4.HealthMaximum), playerSlot4.Data?.silk ?? 0, Math.Max(1, playerSlot4.SilkMaximum));
				}
				if (hint >= 0)
				{
					string text = s.Rescue.BindingHint(s.Slots[hint]);
					hintLine = ((text == "—") ? "" : RescueInstruction(names[hint], LocalText.Binding(text), LocalText.T));
					hintDetail = "Muévete con la seda; vuelve a pulsar para aterrizar.";
				}
				if (notices.Active)
				{
					PartyNotice current = notices.Current;
					string text2 = names[current.Slot];
					noticeLine = current.Kind switch
					{
						PartyNoticeKind.Joined => LocalText.F("{0} se ha unido", text2), 
						PartyNoticeKind.Left => LocalText.F("{0} ha salido", text2), 
						PartyNoticeKind.Disconnected => LocalText.F("{0} · mando desconectado", text2), 
						_ => LocalText.F("{0} vuelve al grupo", text2), 
					};
					noticeDetail = ((current.Kind == PartyNoticeKind.Disconnected) ? LocalText.F("Reconecta o asigna un mando en {0}", LocalText.Binding(s.Settings.MenuKey.Value.MainKey.ToString())) : LocalText.F("{0} / {1} jugadores", Math.Max(1, s.Count), 8));
				}
			}
		}
		catch (Exception error)
		{
			Fail(error);
		}
	}

	internal static string RescueInstruction(string name, string binding, Func<string, string> translate)
	{
		return string.Format(translate("{0} · Mantén {1} para iniciar el rescate"), name, translate(binding));
	}

	private void Clear()
	{
		bound = false;
		notices.Clear();
		RescueHintEpisode[] array = hints;
		for (int i = 0; i < array.Length; i++)
		{
			array[i].Clear();
		}
		Array.Clear(projected, 0, 8);
		Array.Clear(outside, 0, 8);
		hint = -1;
		hintCursor = 0;
		hintLine = (noticeLine = "");
		nextLabels = 0f;
	}

	private void Fail(Exception error)
	{
		retryAt = Time.unscaledTime + 3f;
		s.HudArt.LastError = "Party guidance: " + error.GetBaseException().Message;
	}

	private void Styles()
	{
		if (name == null)
		{
			name = MenuArt.LabelStyle(14, TextAnchor.MiddleCenter);
		}
		if (detail == null)
		{
			detail = MenuArt.LabelStyle(11, TextAnchor.MiddleCenter);
		}
		if (message == null)
		{
			message = MenuArt.LabelStyle(16, TextAnchor.MiddleCenter);
		}
		if (help == null)
		{
			help = MenuArt.LabelStyle(15, TextAnchor.MiddleCenter);
		}
		GUIStyle? gUIStyle = name;
		GUIStyle? gUIStyle2 = detail;
		GUIStyle? gUIStyle3 = message;
		bool flag = (help.wordWrap = false);
		bool flag3 = (gUIStyle3.wordWrap = flag);
		bool wordWrap = (gUIStyle2.wordWrap = flag3);
		gUIStyle.wordWrap = wordWrap;
		GUIStyle? gUIStyle4 = name;
		GUIStyle? gUIStyle5 = detail;
		GUIStyle? gUIStyle6 = message;
		TextClipping textClipping = (help.clipping = TextClipping.Clip);
		TextClipping textClipping3 = (gUIStyle6.clipping = textClipping);
		TextClipping clipping = (gUIStyle5.clipping = textClipping3);
		gUIStyle4.clipping = clipping;
		Font font = MenuArt.Font;
		GUIStyle? gUIStyle7 = name;
		GUIStyle? gUIStyle8 = detail;
		GUIStyle? gUIStyle9 = message;
		Font font2 = (help.font = font);
		Font font4 = (gUIStyle9.font = font2);
		Font font6 = (gUIStyle8.font = font4);
		gUIStyle7.font = font6;
	}

	internal void Draw()
	{
		if (Event.current.type != EventType.Repaint || Time.unscaledTime < retryAt)
		{
			return;
		}
		Matrix4x4 matrix = GUI.matrix;
		Color color = GUI.color;
		try
		{
			if (!s.HudArt.CanPresent)
			{
				return;
			}
			float num = Mathf.Min((float)Screen.width / 1280f, (float)Screen.height / 720f);
			if (num <= 0f)
			{
				return;
			}
			Styles();
			GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, Vector3.one * num);
			float num2 = (float)Screen.width / num;
			float num3 = (float)Screen.height / num;
			layout.Begin(new MenuBounds(viewport.x / num, viewport.y / num, viewport.width / num, viewport.height / num));
			PlayerSlot[] slots;
			if (s.HudArt.Visible)
			{
				int num4 = 0;
				slots = s.Slots;
				for (int i = 0; i < slots.Length; i++)
				{
					if (slots[i].Requested)
					{
						num4++;
					}
				}
				HudLayout hudLayout = HudLayout.Fit(Screen.width, Screen.height, num4, s.Settings.HudScale.Value, s.Settings.HudAnchor.Value, 1);
				double num5 = hudLayout.Scale / (double)num;
				layout.Reserve(new MenuBounds(hudLayout.Left * num5 - 6.0, hudLayout.Top * num5 - 6.0, hudLayout.Width * num5 + 12.0, hudLayout.Height * num5 + 12.0));
			}
			if (s.Settings.PartyHints.Value && !s.Transitions.Pending)
			{
				if (notices.Active)
				{
					Rect rect = new Rect(num2 - 312f, (s.Settings.HudAnchor.Value == 1) ? 26f : (num3 - 88f), 288f, 60f);
					layout.Reserve(Bounds(rect));
					DrawNotice(rect);
				}
				else if (hint >= 0 && hints[hint].Active && hintLine.Length > 0)
				{
					Rect rect2 = new Rect((num2 - 580f) * 0.5f, (s.Settings.HudAnchor.Value == 1) ? 22f : (num3 - 84f), 580f, 56f);
					layout.Reserve(Bounds(rect2));
					DrawHint(rect2);
				}
			}
			if (s.Transitions.Pending)
			{
				layout.Reserve(new MenuBounds(num2 - 253f, (s.Settings.HudAnchor.Value == 1) ? 19f : (num3 - 103f), 238.0, 80.0));
			}
			if (s.Count < 2)
			{
				return;
			}
			slots = s.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				int index = playerSlot.Index;
				if (!projected[index] || (outside[index] ? (!s.Settings.EdgeMarkers.Value) : (!s.Settings.ShowBadges.Value)))
				{
					continue;
				}
				int? num6 = (outside[index] ? s.Rescue.OffscreenWarning(playerSlot) : ((int?)null));
				if (!num6.HasValue)
				{
					goto IL_048a;
				}
				int valueOrDefault = num6.GetValueOrDefault();
				string text;
				if (valueOrDefault <= 0)
				{
					if (valueOrDefault != 0)
					{
						goto IL_048a;
					}
					text = LocalText.F("{0} · Buscando suelo para el rescate", names[index]);
				}
				else
				{
					text = LocalText.F("{0} · Rescate en {1} s", names[index], num6.Value);
				}
				goto IL_0495;
				IL_0495:
				string text2 = text;
				content[index].text = text2;
				float num7 = Mathf.Clamp(name.CalcSize(content[index]).x + 18f, 48f, 300f);
				bool value = s.Settings.DetailedBadges.Value;
				if (value)
				{
					num7 = Mathf.Max(236f, num7);
				}
				float num8 = (outside[index] ? 20 : 0);
				if (layout.Place(points[index].x / num, points[index].y / num, num7 + num8, value ? 42 : 24, outside[index], out var result, out var dx, out var dy))
				{
					Rect rect3 = new Rect((float)result.X, (float)result.Y, (float)result.Width, (float)result.Height);
					if (outside[index])
					{
						Arrow(new Vector2(rect3.x + 9f, rect3.y + 12f), new Vector2((float)dx, (float)dy), PlayerSlot.Colors[index]);
						rect3.x += 20f;
						rect3.width -= 20f;
					}
					ShadowLabel(new Rect(rect3.x, rect3.y, rect3.width, 24f), text2, name, PlayerSlot.Colors[index], localize: false);
					if (value)
					{
						ShadowLabel(new Rect(rect3.x, rect3.y + 22f, rect3.width, 18f), details[index], detail, MenuArt.Paper);
					}
				}
				continue;
				IL_048a:
				text = names[index];
				goto IL_0495;
			}
		}
		catch (Exception error)
		{
			Fail(error);
		}
		finally
		{
			GUI.matrix = matrix;
			GUI.color = color;
		}
	}

	private static MenuBounds Bounds(Rect r)
	{
		return new MenuBounds(r.x, r.y, r.width, r.height);
	}

	private void DrawNotice(Rect rect)
	{
		float num = (float)notices.Opacity;
		Color color = PlayerSlot.Colors[notices.Current.Slot];
		color.a = num;
		MenuArt.HudGlyph(new Rect(rect.x - 8f, rect.y - 6f, rect.width + 16f, rect.height + 12f), 9, new Color(1f, 1f, 1f, 0.65f * num));
		ShadowLabel(new Rect(rect.x, rect.y, rect.width, 28f), noticeLine, message, new Color(MenuArt.Paper.r, MenuArt.Paper.g, MenuArt.Paper.b, num));
		ShadowLabel(new Rect(rect.x, rect.y + 28f, rect.width, 19f), noticeDetail, detail, new Color(MenuArt.Muted.r, MenuArt.Muted.g, MenuArt.Muted.b, num));
		MenuArt.Solid(new Rect(rect.center.x - 19f, rect.y + 53f, 38f, 1f), color);
	}

	private void DrawHint(Rect rect)
	{
		float num = (float)hints[hint].Opacity;
		MenuArt.HudGlyph(new Rect(rect.x - 8f, rect.y - 5f, rect.width + 16f, rect.height + 10f), 9, new Color(1f, 1f, 1f, 0.55f * num));
		ShadowLabel(new Rect(rect.x, rect.y, rect.width, 28f), hintLine, help, new Color(MenuArt.Paper.r, MenuArt.Paper.g, MenuArt.Paper.b, num));
		ShadowLabel(new Rect(rect.x, rect.y + 28f, rect.width, 20f), hintDetail, detail, new Color(MenuArt.Muted.r, MenuArt.Muted.g, MenuArt.Muted.b, num));
	}

	private static void ShadowLabel(Rect rect, string label, GUIStyle style, Color tint, bool localize = true)
	{
		GUI.color = new Color(0f, 0f, 0f, 0.85f * tint.a);
		MenuArt.LabelFitted(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), label, style, 11, localize);
		GUI.color = tint;
		MenuArt.LabelFitted(rect, label, style, 11, localize);
	}

	private static void Arrow(Vector2 point, Vector2 direction, Color tint)
	{
		MenuArt.EdgeArrow(point, direction, tint);
	}
}
