using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Local8.Silksong.Core;
using Local8.Silksong.Native;
using TMPro;
using UnityEngine;

namespace Local8.Silksong.UI;

internal static class MenuArt
{
	private static Texture2D? hudAtlas;

	private static Texture2D? panelGradient;

	private static Texture2D? edgeArrow;

	private static bool hudAttempted;

	private static readonly Dictionary<int, Texture2D> threads = new Dictionary<int, Texture2D>();

	private static readonly Dictionary<(int, int, int), Texture2D> frames = new Dictionary<(int, int, int), Texture2D>();

	private static int framePixels;

	internal static readonly Color Paper = Tone(SilkMenuStyle.Paper);

	internal static readonly Color Muted = Tone(SilkMenuStyle.Muted);

	internal static readonly Color Gold = Tone(SilkMenuStyle.Gold);

	internal static readonly Color Thread = Tone(SilkMenuStyle.Thread);

	private static Font? font;

	private static Font? systemFont;

	private static float nextFont;

	private static int fontScore = -1;

	private static string fontSample = "";

	private static GUIStyle? cap;

	private static GUIStyle? smallCap;

	private static GUIStyle? slider;

	private static GUIStyle? thumb;

	private static GUISkin? skin;

	private static readonly GUIContent fittedLabel = new GUIContent();

	private static readonly MenuTooltip helpDelay = new MenuTooltip();

	private static GUIStyle? helpStyle;

	internal static string? Failure { get; private set; }

	internal static Font? Font
	{
		get
		{
			string text = LocalText.FontSample;
			if (fontSample != text)
			{
				if ((bool)systemFont)
				{
					UnityEngine.Object.Destroy(systemFont);
				}
				MenuArt.font = (systemFont = null);
				fontSample = text;
				fontScore = -1;
				nextFont = 0f;
			}
			if ((!MenuArt.font || fontScore < 20) && Time.unscaledTime >= nextFont)
			{
				nextFont = Time.unscaledTime + 5f;
				int num = -1;
				List<Font> list = new List<Font>(Resources.FindObjectsOfTypeAll<Font>());
				TMP_FontAsset[] array = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
				foreach (TMP_FontAsset tMP_FontAsset in array)
				{
					if ((bool)tMP_FontAsset && (bool)tMP_FontAsset.sourceFontFile)
					{
						list.Add(tMP_FontAsset.sourceFontFile);
					}
				}
				foreach (Font item in list)
				{
					if (Supports(item, text))
					{
						string text2 = item.name.ToLowerInvariant();
						int num2;
						if (text2.Contains("perpetua"))
						{
							num2 = 40;
						}
						else if (text2.Contains("trajan"))
						{
							num2 = 30;
						}
						else
						{
							num2 = (text2.Contains("garamond") ? 20 : (text2.Contains("liberationserif") ? 10 : 0));
						}
						if (num2 > num)
						{
							num = num2;
							MenuArt.font = item;
							fontScore = num2;
						}
					}
				}
				if (num < 0 && !MenuArt.font)
				{
					Font font = UnityEngine.Font.CreateDynamicFontFromOSFont(text switch
					{
						"遊設定あア" => new string[4] { "Yu Gothic", "Meiryo", "Hiragino Sans", "Noto Sans CJK JP" }, 
						"한글설정" => new string[3] { "Malgun Gothic", "Apple SD Gothic Neo", "Noto Sans CJK KR" }, 
						"设置远线" => new string[3] { "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC" }, 
						"設定遠線" => new string[3] { "Microsoft JhengHei", "PingFang TC", "Noto Sans CJK TC" }, 
						_ => new string[4] { "Georgia", "Segoe UI", "Liberation Serif", "Noto Sans" }, 
					}, 18);
					if (Supports(font, text))
					{
						font.hideFlags = HideFlags.HideAndDontSave;
						MenuArt.font = (systemFont = font);
						fontScore = 20;
					}
					else if ((bool)font)
					{
						UnityEngine.Object.Destroy(font);
					}
				}
				else if ((bool)MenuArt.font && text != "ñéÅß")
				{
					fontScore = 20;
				}
			}
			if (!MenuArt.font)
			{
				return GUI.skin.font;
			}
			return MenuArt.font;
		}
	}

	internal static GUISkin Skin
	{
		get
		{
			if (!skin)
			{
				skin = UnityEngine.Object.Instantiate(GUI.skin);
				skin.hideFlags = HideFlags.HideAndDontSave;
				skin.label = new GUIStyle(skin.label)
				{
					font = Font,
					fontSize = 17,
					wordWrap = true
				};
				skin.label.normal.textColor = Paper;
				skin.toggle = new GUIStyle(skin.toggle)
				{
					font = Font,
					fontSize = 16,
					wordWrap = true
				};
				skin.horizontalSlider.margin = new RectOffset(3, 3, 10, 10);
				skin.textField = new GUIStyle(skin.textField)
				{
					font = Font,
					fontSize = 17,
					fixedHeight = 36f,
					padding = new RectOffset(8, 8, 6, 4),
					richText = false
				};
				GUIStyleState[] array = new GUIStyleState[4]
				{
					skin.textField.normal,
					skin.textField.hover,
					skin.textField.active,
					skin.textField.focused
				};
				foreach (GUIStyleState obj in array)
				{
					obj.background = null;
					obj.textColor = Paper;
				}
				skin.settings.cursorColor = Paper;
				skin.settings.selectionColor = Tone(SilkMenuStyle.Selected, 0.9f);
				skin.verticalScrollbar = new GUIStyle(GUIStyle.none)
				{
					fixedWidth = 12f,
					margin = new RectOffset(4, 1, 2, 2)
				};
				skin.verticalScrollbarThumb = new GUIStyle(GUIStyle.none)
				{
					fixedWidth = 6f,
					border = new RectOffset(),
					margin = new RectOffset(3, 3, 0, 0)
				};
				array = new GUIStyleState[3]
				{
					skin.verticalScrollbarThumb.normal,
					skin.verticalScrollbarThumb.hover,
					skin.verticalScrollbarThumb.active
				};
				for (int i = 0; i < array.Length; i++)
				{
					array[i].background = Texture2D.whiteTexture;
				}
				skin.verticalScrollbarUpButton = new GUIStyle(GUIStyle.none)
				{
					fixedHeight = 0f
				};
				skin.verticalScrollbarDownButton = new GUIStyle(GUIStyle.none)
				{
					fixedHeight = 0f
				};
			}
			Font font = Font;
			skin.font = font;
			GUIStyle label = skin.label;
			GUIStyle toggle = skin.toggle;
			Font font2 = (skin.textField.font = font);
			Font font4 = (toggle.font = font2);
			label.font = font4;
			return skin;
		}
	}

	internal static Color Tone(MenuTint c, float alpha = 1f)
	{
		return new Color((float)(int)c.R / 255f, (float)(int)c.G / 255f, (float)(int)c.B / 255f, alpha);
	}

	private static bool Supports(Font? candidate, string sample)
	{
		if (!candidate || !candidate.HasCharacter('A'))
		{
			return false;
		}
		foreach (char c in sample)
		{
			if (!candidate.HasCharacter(c))
			{
				return false;
			}
		}
		return true;
	}

	internal static GUIStyle LabelStyle(int size, TextAnchor anchor = TextAnchor.MiddleLeft)
	{
		return new GUIStyle(GUI.skin.label)
		{
			font = Font,
			fontSize = size,
			alignment = anchor,
			wordWrap = true,
			richText = false,
			normal = 
			{
				textColor = Paper
			}
		};
	}

	internal static void Prepare()
	{
		EquipmentSilkArt.Prepare();
		if (EquipmentSilkArt.Failure.Length > 0)
		{
			Failure = EquipmentSilkArt.Failure;
		}
	}

	internal static void WindowFill(Rect r)
	{
		if (!panelGradient)
		{
			panelGradient = new Texture2D(1, 128, TextureFormat.RGBA32, mipChain: false)
			{
				name = "Local8.SilkInk",
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp,
				hideFlags = HideFlags.HideAndDontSave
			};
			for (int i = 0; i < 128; i++)
			{
				panelGradient.SetPixel(0, i, Tone(SilkMenuStyle.Background(1.0 - (double)i / 127.0)));
			}
			panelGradient.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		}
		Color color = GUI.color;
		try
		{
			GUI.color = Color.white;
			GUI.DrawTexture(r, panelGradient);
		}
		finally
		{
			GUI.color = color;
		}
	}

	internal static void Panel(Rect r, bool dim = true, bool ornament = true)
	{
		Prepare();
		if (dim)
		{
			Matrix4x4 matrix = GUI.matrix;
			try
			{
				GUI.matrix = Matrix4x4.identity;
				Solid(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0.04f, 0.065f, 0.055f, 0.28f));
			}
			finally
			{
				GUI.matrix = matrix;
			}
		}
		WindowFill(r);
		Frame(r, EquipmentSilkArt.Alpha(Thread, 0.65f), 36f);
		if (ornament)
		{
			Ornament(new Rect(r.center.x - 100f, r.y + 72f, 200f, 24f));
		}
	}

	internal static void Ornament(Rect r)
	{
		EquipmentSilkArt.Glyph(r, EquipmentGlyph.Title, Gold);
	}

	internal static void EdgeArrow(Vector2 at, Vector2 direction, Color tint)
	{
		if (!edgeArrow)
		{
			edgeArrow = new Texture2D(16, 16, TextureFormat.RGBA32, mipChain: false)
			{
				name = "Local8.EdgeArrow",
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp,
				hideFlags = HideFlags.HideAndDontSave
			};
			for (int i = 0; i < 16; i++)
			{
				for (int j = 0; j < 16; j++)
				{
					edgeArrow.SetPixel(j, 15 - i, new Color(1f, 1f, 1f, Local8.Silksong.Core.EdgeArrow.Pixel(j, i) ? 1 : 0));
				}
			}
			edgeArrow.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		}
		Matrix4x4 matrix = GUI.matrix;
		Color color = GUI.color;
		try
		{
			GUI.color = tint;
			GUI.matrix = matrix * Matrix4x4.TRS(new Vector3(at.x, at.y, 0f), Quaternion.Euler(0f, 0f, (float)Local8.Silksong.Core.EdgeArrow.Angle(direction.x, direction.y)), Vector3.one);
			GUI.DrawTexture(new Rect(-8f, -8f, 16f, 16f), edgeArrow);
		}
		finally
		{
			GUI.matrix = matrix;
			GUI.color = color;
		}
	}

	internal static Rect At(MenuBounds b, float x, float y)
	{
		return new Rect(x + (float)b.X, y + (float)b.Y, (float)b.Width, (float)b.Height);
	}

	internal static void Rule(Rect r, Color tint)
	{
		if (r.width <= 0f)
		{
			return;
		}
		int num = Mathf.Clamp(Mathf.CeilToInt(r.width), 2, 2048);
		if (!threads.TryGetValue(num, out Texture2D value))
		{
			if (threads.Count >= 32)
			{
				foreach (Texture2D value2 in threads.Values)
				{
					UnityEngine.Object.Destroy(value2);
				}
				threads.Clear();
			}
			value = new Texture2D(num, 1, TextureFormat.RGBA32, mipChain: false)
			{
				name = "Local8.MenuThread",
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp,
				hideFlags = HideFlags.HideAndDontSave
			};
			for (int i = 0; i < num; i++)
			{
				value.SetPixel(i, 0, new Color(1f, 1f, 1f, (float)MenuFrameLayout.ThreadAlpha(i, num)));
			}
			value.Apply(updateMipmaps: false, makeNoLongerReadable: true);
			threads.Add(num, value);
		}
		Color color = GUI.color;
		try
		{
			GUI.color = tint;
			GUI.DrawTexture(new Rect(r.x, r.center.y, r.width, 1f), value);
		}
		finally
		{
			GUI.color = color;
		}
	}

	internal static GUIStyle ButtonStyle(GUIStyle source)
	{
		GUIStyle gUIStyle = new GUIStyle(source)
		{
			font = Font,
			fontSize = 17,
			fontStyle = FontStyle.Bold,
			fixedHeight = 40f,
			alignment = TextAnchor.MiddleCenter,
			padding = new RectOffset(12, 12, 5, 5),
			border = new RectOffset(),
			wordWrap = true,
			richText = false
		};
		GUIStyleState[] array = new GUIStyleState[8] { gUIStyle.normal, gUIStyle.hover, gUIStyle.active, gUIStyle.focused, gUIStyle.onNormal, gUIStyle.onHover, gUIStyle.onActive, gUIStyle.onFocused };
		foreach (GUIStyleState obj in array)
		{
			obj.background = null;
			obj.textColor = Paper;
		}
		return gUIStyle;
	}

	internal static bool Button(string label, GUIStyle style, bool selected = false, string? id = null)
	{
		return Button(GUILayoutUtility.GetRect(GUIContent.none, style, GUILayout.Height((style.fixedHeight > 0f) ? style.fixedHeight : 40f), GUILayout.ExpandWidth(expand: true)), label, style, selected, id);
	}

	internal static bool Button(Rect r, string label, GUIStyle style, bool selected = false, string? id = null, string? help = null)
	{
		string text = id ?? label;
		PanelNavigation current = PanelNavigation.Current;
		current?.Register(text, r);
		current?.Hover(text, r);
		bool flag = GUI.enabled && r.Contains(Event.current.mousePosition);
		bool flag2 = text.StartsWith("player:", StringComparison.Ordinal);
		Color color = (GUI.enabled ? Gold : EquipmentSilkArt.Alpha(Muted, 0.45f));
		if (!flag2)
		{
			Surface(r, flag, selected);
		}
		else if (selected | flag)
		{
			Solid(new Rect(r.x + 4f, r.y + 3f, r.width - 8f, r.height - 6f), Tone(selected ? SilkMenuStyle.Selected : SilkMenuStyle.Hover));
			Rule(new Rect(r.x + 18f, r.yMax - 3f, r.width - 36f, 1f), color);
		}
		if (selected && !flag2)
		{
			EquipmentSilkArt.Glyph(new Rect(r.x + 6f, r.center.y - 7f, 14f, 14f), EquipmentGlyph.Pointer, color);
		}
		string text2 = help ?? MenuHints.For(text, label);
		current?.HelpFor(text, text2);
		bool flag3 = FittedButton(r, new GUIContent(LocalText.T(label), LocalText.T(text2)), style);
		if (flag3)
		{
			current?.Mouse(text);
		}
		current?.Mark(text, r);
		int num;
		if (!flag3)
		{
			if (current == null)
			{
				num = 0;
			}
			else
			{
				num = (current.Activate(text) ? 1 : 0);
				if (num != 0)
				{
					goto IL_01b4;
				}
			}
			goto IL_01ca;
		}
		num = 1;
		goto IL_01b4;
		IL_01ca:
		return (byte)num != 0;
		IL_01b4:
		NativeMenuAudio.Play((!(text == "panel:close")) ? MenuSound.Submit : MenuSound.Close);
		goto IL_01ca;
	}

	internal static void Surface(Rect r, bool hover, bool selected)
	{
		Rect r2 = new Rect(r.x + 2f, r.y + 2f, r.width - 4f, r.height - 4f);
		MenuTint c;
		if (selected)
		{
			c = SilkMenuStyle.Selected;
		}
		else
		{
			c = (hover ? SilkMenuStyle.Hover : SilkMenuStyle.Well);
		}
		Solid(r2, Tone(c));
		Color tint = EquipmentSilkArt.Alpha((selected | hover) ? Paper : Thread, (selected | hover) ? 0.95f : 0.62f);
		Frame(r, tint);
		if (hover && !selected)
		{
			EquipmentSilkArt.Glyph(new Rect(r.x + 7f, r.center.y - 6f, 12f, 12f), EquipmentGlyph.Pointer, Gold);
		}
	}

	internal static void Frame(Rect r, Color tint, float limit = 21f)
	{
		int num = Mathf.Clamp(Mathf.RoundToInt(r.width), 2, 2048);
		int num2 = Mathf.Clamp(Mathf.RoundToInt(r.height), 2, 1536);
		int num3 = Math.Max(1, (int)MenuFrameLayout.Corner(num, num2, limit));
		(int, int, int) key = (num, num2, num3);
		float[] array = EquipmentSilkArt.FrameCorner();
		if (array == null)
		{
			return;
		}
		if (!frames.TryGetValue(key, out Texture2D value))
		{
			if (frames.Count >= 32 || framePixels + num * num2 > 6291456)
			{
				ReleaseFrames();
			}
			byte[] array2 = MenuFrameLayout.Mask(num, num2, num3, array);
			Color32[] array3 = new Color32[array2.Length];
			for (int i = 0; i < num2; i++)
			{
				for (int j = 0; j < num; j++)
				{
					array3[(num2 - 1 - i) * num + j] = new Color32(byte.MaxValue, byte.MaxValue, byte.MaxValue, array2[i * num + j]);
				}
			}
			value = new Texture2D(num, num2, TextureFormat.RGBA32, mipChain: false)
			{
				name = "Local8.MenuFrame",
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp,
				hideFlags = HideFlags.HideAndDontSave
			};
			value.SetPixels32(array3);
			value.Apply(updateMipmaps: false, makeNoLongerReadable: true);
			frames.Add(key, value);
			framePixels += num * num2;
		}
		Color color = GUI.color;
		try
		{
			GUI.color = tint;
			GUI.DrawTexture(r, value);
		}
		finally
		{
			GUI.color = color;
		}
	}

	private static void ReleaseFrames()
	{
		foreach (Texture2D value in frames.Values)
		{
			UnityEngine.Object.Destroy(value);
		}
		frames.Clear();
		framePixels = 0;
	}

	internal static void ResetHelp()
	{
		helpDelay.Reset();
	}

	internal static void Help(string description, float scale, bool allowed = true)
	{
		if (Event.current.type != EventType.Repaint)
		{
			return;
		}
		if (!allowed)
		{
			helpDelay.Reset();
			return;
		}
		string text = LocalText.T(description);
		if (helpDelay.Ready(text, Time.unscaledTime))
		{
			if (helpStyle == null)
			{
				helpStyle = LabelStyle(16);
			}
			helpStyle.font = Font;
			float num = Mathf.Min(350f, (float)Screen.width / scale - 24f);
			float num2 = helpStyle.CalcHeight(new GUIContent(text), num - 32f) + 30f;
			Vector2 vector = PanelNavigation.Current?.HelpAnchor ?? Event.current.mousePosition;
			MenuBounds b = MenuTooltip.Place(vector.x, vector.y, num, num2, (float)Screen.width / scale, (float)Screen.height / scale);
			if (b.Valid)
			{
				Rect r = At(b, 0f, 0f);
				Solid(r, Tone(SilkMenuStyle.Well));
				Surface(r, hover: false, selected: true);
				GUI.Label(new Rect(r.x + 16f, r.y + 12f, r.width - 32f, r.height - 24f), text, helpStyle);
			}
		}
	}

	private static bool FittedButton(Rect r, GUIContent content, GUIStyle style)
	{
		int fontSize = style.fontSize;
		try
		{
			while (style.fontSize > 12 && style.CalcHeight(content, r.width) > r.height)
			{
				style.fontSize--;
			}
			return GUI.Button(r, content, style);
		}
		finally
		{
			style.fontSize = fontSize;
		}
	}

	internal static void LabelFitted(Rect rect, string label, GUIStyle style, int minimum = 11, bool localize = true)
	{
		int fontSize = style.fontSize;
		fittedLabel.text = (localize ? LocalText.T(label) : label);
		try
		{
			while (style.fontSize > minimum && style.CalcSize(fittedLabel).x > rect.width)
			{
				style.fontSize--;
			}
			GUI.Label(rect, fittedLabel, style);
		}
		finally
		{
			style.fontSize = fontSize;
			fittedLabel.text = "";
		}
	}

	internal static bool KeyCap(Rect r, string label, bool waiting = false, bool selected = false, string? id = null)
	{
		if (cap == null)
		{
			cap = LabelStyle(16, TextAnchor.MiddleCenter);
		}
		if (smallCap == null)
		{
			smallCap = LabelStyle(12, TextAnchor.MiddleCenter);
		}
		bool hover = GUI.enabled && r.Contains(Event.current.mousePosition);
		Surface(r, hover, waiting | selected);
		GUIStyle? gUIStyle = cap;
		Font font = (smallCap.font = Font);
		gUIStyle.font = font;
		string text = id ?? label;
		PanelNavigation current = PanelNavigation.Current;
		current?.Register(text, r);
		string text2 = (waiting ? "…" : LocalText.Binding(label));
		current?.Hover(text, r);
		current?.HelpFor(text, MenuHints.For("bind:" + text, label));
		bool flag = GUI.Button(r, new GUIContent(text2, LocalText.T(MenuHints.For("bind:" + text, label))), (text2.Length > 13) ? smallCap : cap);
		if (flag)
		{
			current?.Mouse(text);
		}
		current?.Mark(text, r);
		int num;
		if (!flag)
		{
			if (current == null)
			{
				num = 0;
			}
			else
			{
				num = (current.Activate(text) ? 1 : 0);
				if (num != 0)
				{
					goto IL_0122;
				}
			}
			goto IL_0128;
		}
		num = 1;
		goto IL_0122;
		IL_0122:
		NativeMenuAudio.Play(MenuSound.Submit);
		goto IL_0128;
		IL_0128:
		return (byte)num != 0;
	}

	internal static void Focus(Rect r)
	{
		Color color = EquipmentSilkArt.Alpha(Gold, 0.95f);
		Solid(new Rect(r.x, r.y, 6f, 1f), color);
		Solid(new Rect(r.x, r.y, 1f, 6f), color);
		Solid(new Rect(r.xMax - 6f, r.y, 6f, 1f), color);
		Solid(new Rect(r.xMax - 1f, r.y, 1f, 6f), color);
		Solid(new Rect(r.x, r.yMax - 1f, 6f, 1f), color);
		Solid(new Rect(r.x, r.yMax - 6f, 1f, 6f), color);
		Solid(new Rect(r.xMax - 6f, r.yMax - 1f, 6f, 1f), color);
		Solid(new Rect(r.xMax - 1f, r.yMax - 6f, 1f, 6f), color);
	}

	internal static bool Toggle(string id, string label, bool value, GUIStyle style)
	{
		Rect rect = GUILayoutUtility.GetRect(200f, 44f, GUILayout.ExpandWidth(expand: true));
		PanelNavigation current = PanelNavigation.Current;
		current?.Register(id, rect);
		current?.Hover(id, rect);
		current?.HelpFor(id, MenuHints.For(id, label));
		Surface(rect, GUI.enabled && rect.Contains(Event.current.mousePosition), selected: false);
		bool flag = GUI.Button(rect, new GUIContent("", LocalText.T(MenuHints.For(id, label))), GUIStyle.none);
		if (flag)
		{
			current?.Mouse(id);
		}
		bool enabled = GUI.enabled;
		Solid(new Rect(rect.x + 8f, rect.yMax - 1f, rect.width - 16f, 1f), EquipmentSilkArt.Alpha(Thread, 0.16f));
		Color color = GUI.color;
		try
		{
			GUI.color = (enabled ? Color.white : Muted);
			LocalText.Label(new Rect(rect.x + 12f, rect.y + 4f, rect.width - 120f, rect.height - 8f), label, style);
			LocalText.Label(new Rect(rect.xMax - 91f, rect.y + 4f, 46f, rect.height - 8f), value ? "Sí" : "No", style);
			Rect target = new Rect(rect.xMax - 37f, rect.center.y - 11f, 22f, 22f);
			int glyph = (value ? 5 : 6);
			Color color2;
			if (enabled)
			{
				color2 = (value ? Gold : Muted);
			}
			else
			{
				color2 = EquipmentSilkArt.Alpha(Muted, 0.45f);
			}
			EquipmentSilkArt.Glyph(target, (EquipmentGlyph)glyph, color2);
		}
		finally
		{
			GUI.color = color;
		}
		current?.Mark(id, rect);
		int num;
		if (!flag)
		{
			if (current == null)
			{
				num = 0;
			}
			else
			{
				num = (current.Activate(id) ? 1 : 0);
				if (num != 0)
				{
					goto IL_0215;
				}
			}
			goto IL_021b;
		}
		num = 1;
		goto IL_0215;
		IL_0215:
		NativeMenuAudio.Play(MenuSound.Submit);
		goto IL_021b;
		IL_021b:
		if (num == 0)
		{
			return value;
		}
		return !value;
	}

	internal static float Slider(string id, string label, float value, float min, float max, float step, string suffix, GUIStyle labelStyle, GUIStyle valueStyle, GUIStyle buttonStyle, string? displayValue = null)
	{
		value = (float)MenuValue.Snap(value, min, max, 0.0);
		Rect rect = GUILayoutUtility.GetRect(200f, 66f, GUILayout.ExpandWidth(expand: true));
		PanelNavigation current = PanelNavigation.Current;
		current?.Register(id, rect, MenuControlKind.Slider);
		if (Event.current.type == EventType.MouseDown && rect.Contains(Event.current.mousePosition))
		{
			current?.Mouse(id);
		}
		current?.HelpFor(id, MenuHints.For(id, label));
		LocalText.Label(new Rect(rect.x + 12f, rect.y, rect.width - 132f, 30f), new GUIContent(label, MenuHints.For(id, label)), labelStyle);
		LocalText.Label(new Rect(rect.xMax - 118f, rect.y, 106f, 30f), displayValue ?? (value.ToString("0.##") + suffix), valueStyle);
		if (slider == null)
		{
			slider = new GUIStyle(GUIStyle.none)
			{
				fixedHeight = 24f
			};
		}
		if (thumb == null)
		{
			thumb = new GUIStyle(GUIStyle.none)
			{
				fixedWidth = 22f,
				fixedHeight = 24f
			};
		}
		Rect position = new Rect(rect.x + 48f, rect.y + 33f, rect.width - 96f, 24f);
		float num = GUI.HorizontalSlider(position, value, min, max, slider, thumb);
		Color color = EquipmentSilkArt.Alpha(Thread, GUI.enabled ? 0.42f : 0.22f);
		Color color2 = (GUI.enabled ? Gold : Muted);
		Solid(new Rect(position.x + 10f, position.center.y, position.width - 20f, 1f), color);
		float num2 = ((max > min) ? Mathf.Clamp01((num - min) / (max - min)) : 0f);
		float num3 = position.x + 10f + (position.width - 20f) * num2;
		Solid(new Rect(position.x + 10f, position.center.y - 1f, (position.width - 20f) * num2, 2f), color2);
		EquipmentSilkArt.Glyph(new Rect(num3 - 7f, position.center.y - 9f, 14f, 18f), EquipmentGlyph.Needle, color2);
		int num4 = current?.Adjustment(id) ?? 0;
		if (Step(new Rect(rect.x + 10f, rect.y + 30f, 30f, 30f), "−", buttonStyle))
		{
			num4 = -1;
		}
		if (Step(new Rect(rect.xMax - 40f, rect.y + 30f, 30f, 30f), "+", buttonStyle))
		{
			num4 = 1;
		}
		if (num4 != 0)
		{
			num = (float)MenuValue.Adjust(num, min, max, step, num4);
		}
		else if (Math.Abs(num - value) > 1E-05f)
		{
			num = (float)MenuValue.Snap(num, min, max, step);
		}
		current?.Mark(id, rect);
		if (Math.Abs(num - value) > 1E-05f)
		{
			NativeMenuAudio.Play(MenuSound.Slider);
		}
		return num;
	}

	private static bool Step(Rect r, string label, GUIStyle style)
	{
		return GUI.Button(r, new GUIContent(label, LocalText.T((label == "+") ? "Aumentar" : "Reducir")), style);
	}

	internal static string TextField(string id, string value, int limit, float width)
	{
		Rect rect = GUILayoutUtility.GetRect(width, 36f, GUILayout.Width(width));
		PanelNavigation current = PanelNavigation.Current;
		current?.Register(id, rect, MenuControlKind.Text);
		if (Event.current.type == EventType.MouseDown && rect.Contains(Event.current.mousePosition))
		{
			current?.Mouse(id);
		}
		Solid(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), EquipmentSilkArt.Alpha(Thread, 0.65f));
		GUI.SetNextControlName(id);
		if (current != null && current.Activate(id))
		{
			GUI.FocusControl(id);
		}
		string result = GUI.TextField(rect, value, limit);
		current?.Mark(id, rect);
		return result;
	}

	internal static void Divider()
	{
		Rect rect = GUILayoutUtility.GetRect(1f, 20f, GUILayout.ExpandWidth(expand: true));
		Rule(new Rect(rect.x + 12f, rect.y, rect.width - 24f, rect.height), EquipmentSilkArt.Alpha(Thread, 0.3f));
	}

	internal static void Mask(Rect r, Color tint, bool full)
	{
		tint.a *= (full ? 1f : 0.2f);
		Solid(new Rect(r.x + r.width * 0.19f, r.y + r.height * 0.22f, r.width * 0.62f, r.height * 0.68f), tint);
		Solid(new Rect(r.x + r.width * 0.12f, r.y, r.width * 0.16f, r.height * 0.45f), tint);
		Solid(new Rect(r.x + r.width * 0.72f, r.y, r.width * 0.16f, r.height * 0.45f), tint);
		if (full)
		{
			Solid(new Rect(r.x + r.width * 0.27f, r.y + r.height * 0.43f, r.width * 0.13f, r.height * 0.17f), new Color(0.02f, 0.025f, 0.03f));
			Solid(new Rect(r.x + r.width * 0.6f, r.y + r.height * 0.43f, r.width * 0.13f, r.height * 0.17f), new Color(0.02f, 0.025f, 0.03f));
		}
	}

	internal static void Solid(Rect r, Color color)
	{
		Color color2 = GUI.color;
		try
		{
			GUI.color = color;
			GUI.DrawTexture(r, Texture2D.whiteTexture);
		}
		finally
		{
			GUI.color = color2;
		}
	}

	internal static bool NativeIcon(Rect rect, NativeHudArt.Image? image, Color tint)
	{
		Texture2D texture2D = image?.Texture;
		if (!texture2D)
		{
			return false;
		}
		float num = (float)texture2D.width / (float)texture2D.height;
		Rect position = ((num > rect.width / rect.height) ? new Rect(rect.x, rect.center.y - rect.width / num * 0.5f, rect.width, rect.width / num) : new Rect(rect.center.x - rect.height * num * 0.5f, rect.y, rect.height * num, rect.height));
		Color color = GUI.color;
		try
		{
			GUI.color = tint;
			GUI.DrawTexture(position, texture2D);
		}
		finally
		{
			GUI.color = color;
		}
		return true;
	}

	internal static void HudGlyph(Rect rect, int glyph, Color tint)
	{
		if (!hudAttempted)
		{
			hudAttempted = true;
			try
			{
				using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SilksongLocal8.Hud.Atlas");
				if (stream == null)
				{
					throw new InvalidOperationException("Missing HUD ornament.");
				}
				byte[] array = new byte[stream.Length];
				int num;
				for (int i = 0; i < array.Length; i += num)
				{
					num = stream.Read(array, i, array.Length - i);
					if (num <= 0)
					{
						throw new InvalidOperationException("Incomplete HUD ornament.");
					}
				}
				hudAtlas = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false)
				{
					name = "Local8.HudFallback",
					filterMode = FilterMode.Bilinear,
					wrapMode = TextureWrapMode.Clamp,
					hideFlags = HideFlags.HideAndDontSave
				};
				if (!hudAtlas.LoadImage(array, markNonReadable: true))
				{
					throw new InvalidOperationException("Could not decode HUD ornament.");
				}
			}
			catch (Exception ex)
			{
				Failure = ex.Message;
				if ((bool)hudAtlas)
				{
					UnityEngine.Object.Destroy(hudAtlas);
				}
				hudAtlas = null;
			}
		}
		if (!hudAtlas)
		{
			return;
		}
		Rect texCoords = ((glyph < 8) ? new Rect((float)(glyph % 4) * 0.25f, 1f - (float)(glyph / 4 + 1) * 0.25f, 0.25f, 0.25f) : new Rect(0f, (glyph == 8) ? 0.25f : 0f, 1f, 0.25f));
		Color color = GUI.color;
		try
		{
			GUI.color = tint;
			GUI.DrawTextureWithTexCoords(rect, hudAtlas, texCoords, alphaBlend: true);
		}
		finally
		{
			GUI.color = color;
		}
	}

	internal static void Release()
	{
		EquipmentSilkArt.Release();
		ReleaseFrames();
		if ((bool)edgeArrow)
		{
			UnityEngine.Object.Destroy(edgeArrow);
		}
		edgeArrow = null;
		if ((bool)panelGradient)
		{
			UnityEngine.Object.Destroy(panelGradient);
		}
		panelGradient = null;
		foreach (Texture2D value in threads.Values)
		{
			UnityEngine.Object.Destroy(value);
		}
		threads.Clear();
		if ((bool)hudAtlas)
		{
			UnityEngine.Object.Destroy(hudAtlas);
		}
		hudAtlas = null;
		hudAttempted = false;
		if ((bool)skin)
		{
			UnityEngine.Object.Destroy(skin);
		}
		skin = null;
		if ((bool)systemFont)
		{
			UnityEngine.Object.Destroy(systemFont);
		}
		font = (systemFont = null);
		fontSample = "";
		fontScore = -1;
		nextFont = 0f;
		cap = (smallCap = (slider = (thumb = (helpStyle = null))));
		helpDelay.Reset();
		Failure = null;
	}
}
