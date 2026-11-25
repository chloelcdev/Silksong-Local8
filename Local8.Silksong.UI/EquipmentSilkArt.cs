using System;
using System.IO;
using System.Reflection;
using Local8.Silksong.Core;
using Local8.Silksong.Native;
using UnityEngine;

namespace Local8.Silksong.UI;

internal static class EquipmentSilkArt
{
	private static Texture2D? atlas;

	private static bool attempted;

	private static readonly GUIContent content = new GUIContent();

	private static float[]? cornerAlpha;

	internal static string Failure = "";

	internal static readonly Color Ink = MenuArt.Paper;

	internal static readonly Color Muted = MenuArt.Muted;

	internal static Rect Rect(MenuBounds b)
	{
		return new Rect((float)b.X, (float)b.Y, (float)b.Width, (float)b.Height);
	}

	internal static void Prepare()
	{
		if (attempted)
		{
			return;
		}
		attempted = true;
		try
		{
			using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SilksongLocal8.Equipment.Atlas");
			if (stream == null)
			{
				throw new InvalidOperationException("Equipment artwork missing.");
			}
			byte[] array = new byte[stream.Length];
			int num;
			for (int i = 0; i < array.Length; i += num)
			{
				num = stream.Read(array, i, array.Length - i);
				if (num <= 0)
				{
					throw new InvalidOperationException("Equipment artwork incomplete.");
				}
			}
			atlas = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false)
			{
				name = "Local8.Equipment.Silk",
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp,
				hideFlags = HideFlags.HideAndDontSave
			};
			if (!atlas.LoadImage(array, markNonReadable: false))
			{
				throw new InvalidOperationException("Equipment artwork could not be decoded.");
			}
			Color[] pixels = atlas.GetPixels(0, 336, 64, 64);
			cornerAlpha = new float[4096];
			for (int j = 0; j < 64; j++)
			{
				for (int k = 0; k < 64; k++)
				{
					cornerAlpha[j * 64 + k] = pixels[(63 - j) * 64 + k].a;
				}
			}
			atlas.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		}
		catch (Exception ex)
		{
			Failure = ex.GetBaseException().Message;
			ReleaseTexture();
		}
	}

	internal static float[]? FrameCorner()
	{
		Prepare();
		return cornerAlpha;
	}

	internal static bool Glyph(Rect target, EquipmentGlyph glyph, Color color, bool flipX = false, bool flipY = false)
	{
		Prepare();
		if (!atlas || target.width <= 0f || target.height <= 0f)
		{
			return false;
		}
		MenuBounds menuBounds = EquipmentArtLayout.Cell(glyph);
		if (!menuBounds.Valid)
		{
			return false;
		}
		target = Rect(EquipmentArtLayout.Fit(new MenuBounds(target.x, target.y, target.width, target.height), glyph));
		float num = ((float)menuBounds.X + 0.5f) / 1024f;
		float num2 = 1f - ((float)(menuBounds.Y + menuBounds.Height) - 0.5f) / 512f;
		float num3 = ((float)menuBounds.Width - 1f) / 1024f;
		float num4 = ((float)menuBounds.Height - 1f) / 512f;
		if (flipX)
		{
			num += num3;
			num3 = 0f - num3;
		}
		if (flipY)
		{
			num2 += num4;
			num4 = 0f - num4;
		}
		Color color2 = GUI.color;
		try
		{
			GUI.color = color;
			GUI.DrawTextureWithTexCoords(target, atlas, new Rect(num, num2, num3, num4), alphaBlend: true);
			return true;
		}
		finally
		{
			GUI.color = color2;
		}
	}

	internal static void Window(Rect r)
	{
		Matrix4x4 matrix = GUI.matrix;
		try
		{
			GUI.matrix = Matrix4x4.identity;
			MenuArt.Solid(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0.04f, 0.065f, 0.055f, 0.28f));
		}
		finally
		{
			GUI.matrix = matrix;
		}
		MenuArt.WindowFill(r);
		Frame(r, 42f, 0.7f);
		Glyph(new Rect(r.center.x - 110f, r.y + 55f, 220f, 41.25f), EquipmentGlyph.Title, Ink);
	}

	internal static void Card(Rect r, Color accent, bool ready)
	{
		MenuArt.Solid(new Rect(r.x + 2f, r.y + 2f, r.width - 4f, r.height - 4f), MenuArt.Tone(SilkMenuStyle.Well, 0.42f));
		Frame(r, 32f, 0.42f);
		Glyph(new Rect(r.center.x - 30f, r.y - 5f, 60f, 22.5f), EquipmentGlyph.Crown, Alpha(Ink, 0.53f));
		Glyph(new Rect(r.x + 17f, r.y + 17f, 18f, 18f), EquipmentGlyph.Socket, Alpha(accent, 0.9f));
		if (ready)
		{
			Glyph(new Rect(r.xMax - 35f, r.y + 17f, 18f, 18f), EquipmentGlyph.Ready, Ink);
		}
	}

	private static void Frame(Rect r, float size, float opacity)
	{
		MenuArt.Frame(r, Alpha(MenuArt.Thread, opacity), size);
	}

	internal static void Divider(Rect r, float opacity = 0.45f)
	{
		Glyph(r, EquipmentGlyph.Divider, Alpha(Ink, opacity));
	}

	internal static void Focus(Rect r, bool selected, bool hover)
	{
		if (!selected && !hover)
		{
			return;
		}
		Glyph(r, EquipmentGlyph.Hover, Alpha(Ink, selected ? 1f : 0.45f));
		if (selected)
		{
			if (!Glyph(new Rect(r.x - 2f, r.center.y - 8f, 16f, 16f), EquipmentGlyph.Pointer, MenuArt.Gold))
			{
				MenuArt.Solid(new Rect(r.x + 2f, r.y + 8f, 2f, r.height - 16f), Ink);
			}
			Glyph(new Rect(r.xMax - 14f, r.center.y - 8f, 16f, 16f), EquipmentGlyph.Pointer, Alpha(MenuArt.Gold, 0.9f), flipX: true);
		}
	}

	internal static bool Row(Rect r, GUIStyle style, bool selected, string tooltip)
	{
		bool hover = GUI.enabled && r.Contains(Event.current.mousePosition);
		Focus(r, selected, hover);
		content.text = "";
		content.tooltip = tooltip;
		bool flag = GUI.Button(r, content, style);
		if (flag)
		{
			NativeMenuAudio.Play(MenuSound.Select);
		}
		return flag;
	}

	internal static bool Button(Rect r, string label, GUIStyle style)
	{
		bool flag = GUI.enabled && r.Contains(Event.current.mousePosition);
		Color color = (GUI.enabled ? Ink : Alpha(Muted, 0.5f));
		if (flag)
		{
			Glyph(r, EquipmentGlyph.Hover, Alpha(Ink, 0.7f));
		}
		float num = Math.Min(r.width - 6f, 96f);
		Glyph(new Rect(r.center.x - num * 0.5f, r.yMax - 12f, num, 15f), EquipmentGlyph.ButtonRail, Alpha(color, flag ? 0.9f : 0.38f));
		content.text = "";
		content.tooltip = LocalText.T(label);
		bool flag2 = GUI.Button(r, content, style);
		Color color2 = GUI.color;
		try
		{
			GUI.color = color;
			MenuArt.LabelFitted(r, label, style, 12);
		}
		finally
		{
			GUI.color = color2;
		}
		if (flag2)
		{
			NativeMenuAudio.Play(MenuSound.Submit);
		}
		return flag2;
	}

	internal static bool Arrow(Rect r, bool right, GUIStyle style)
	{
		content.text = "";
		content.tooltip = LocalText.T(right ? "Página siguiente" : "Página anterior");
		bool flag = GUI.Button(r, content, style);
		Glyph(new Rect(r.center.x - 6f, r.center.y - 9f, 14f, 18f), EquipmentGlyph.Back, GUI.enabled ? Ink : Alpha(Muted, 0.35f), right);
		if (flag)
		{
			NativeMenuAudio.Play(MenuSound.Select);
		}
		return flag;
	}

	internal static Color Alpha(Color color, float alpha)
	{
		color.a *= alpha;
		return color;
	}

	private static void ReleaseTexture()
	{
		if ((bool)atlas)
		{
			UnityEngine.Object.Destroy(atlas);
		}
		atlas = null;
		cornerAlpha = null;
	}

	internal static void Release()
	{
		ReleaseTexture();
		attempted = false;
		Failure = "";
		GUIContent gUIContent = content;
		string text = (content.tooltip = "");
		gUIContent.text = text;
	}
}
