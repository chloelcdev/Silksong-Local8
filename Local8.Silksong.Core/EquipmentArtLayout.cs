using System;

namespace Local8.Silksong.Core;

internal static class EquipmentArtLayout
{
	internal const int Width = 1024;

	internal const int Height = 512;

	internal static MenuBounds Cell(EquipmentGlyph glyph)
	{
		return glyph switch
		{
			EquipmentGlyph.Title => new MenuBounds(0.0, 0.0, 512.0, 96.0), 
			EquipmentGlyph.Crown => new MenuBounds(512.0, 0.0, 256.0, 96.0), 
			EquipmentGlyph.Corner => new MenuBounds(0.0, 112.0, 64.0, 64.0), 
			EquipmentGlyph.Pointer => new MenuBounds(80.0, 112.0, 48.0, 48.0), 
			EquipmentGlyph.Lock => new MenuBounds(144.0, 112.0, 32.0, 40.0), 
			EquipmentGlyph.Ready => new MenuBounds(192.0, 112.0, 40.0, 40.0), 
			EquipmentGlyph.Socket => new MenuBounds(240.0, 112.0, 40.0, 40.0), 
			EquipmentGlyph.Bench => new MenuBounds(288.0, 112.0, 40.0, 40.0), 
			EquipmentGlyph.Back => new MenuBounds(336.0, 112.0, 32.0, 40.0), 
			EquipmentGlyph.Divider => new MenuBounds(0.0, 208.0, 384.0, 40.0), 
			EquipmentGlyph.Backdrop => new MenuBounds(512.0, 208.0, 512.0, 256.0), 
			EquipmentGlyph.Hover => new MenuBounds(0.0, 288.0, 480.0, 48.0), 
			EquipmentGlyph.ButtonRail => new MenuBounds(0.0, 368.0, 256.0, 40.0), 
			EquipmentGlyph.Needle => new MenuBounds(384.0, 112.0, 32.0, 64.0), 
			EquipmentGlyph.SilkKnot => new MenuBounds(432.0, 112.0, 48.0, 48.0), 
			EquipmentGlyph.PartyMark => new MenuBounds(768.0, 0.0, 128.0, 96.0), 
			EquipmentGlyph.Camera => new MenuBounds(512.0, 112.0, 48.0, 48.0), 
			EquipmentGlyph.Interface => new MenuBounds(568.0, 112.0, 48.0, 48.0), 
			EquipmentGlyph.Settings => new MenuBounds(624.0, 112.0, 48.0, 48.0), 
			EquipmentGlyph.Reports => new MenuBounds(680.0, 112.0, 48.0, 48.0), 
			_ => default, 
		};
	}

	internal static MenuBounds Fit(MenuBounds target, EquipmentGlyph glyph)
	{
		MenuBounds menuBounds = Cell(glyph);
		if (!target.Valid || !menuBounds.Valid)
		{
			return default;
		}
		if ((uint)(glyph - 10) <= 1u)
		{
			return target;
		}
		double num = Math.Min(target.Width / menuBounds.Width, target.Height / menuBounds.Height);
		double num2 = menuBounds.Width * num;
		double num3 = menuBounds.Height * num;
		return new MenuBounds(target.CenterX - num2 * 0.5, target.CenterY - num3 * 0.5, num2, num3);
	}
}
