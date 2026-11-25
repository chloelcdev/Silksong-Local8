namespace Local8.Silksong.Core;

internal static class SilkMenuStyle
{
	internal static readonly MenuTint Paper = new MenuTint(byte.MaxValue, 248, 232);

	internal static readonly MenuTint Muted = new MenuTint(210, 216, 225);

	internal static readonly MenuTint Gold = new MenuTint(248, 216, 161);

	internal static readonly MenuTint Thread = new MenuTint(182, 194, 211);

	internal static readonly MenuTint Top = new MenuTint(39, 43, 51);

	internal static readonly MenuTint Bottom = new MenuTint(18, 22, 30);

	internal static readonly MenuTint Well = new MenuTint(15, 18, 24);

	internal static readonly MenuTint Selected = new MenuTint(58, 69, 84);

	internal static readonly MenuTint Hover = new MenuTint(46, 55, 68);

	internal const double Veil = 0.28;

	internal const int TitleSize = 32;

	internal const int BodySize = 18;

	internal const int SecondarySize = 14;

	internal const int ButtonSize = 17;

	internal const int SmallSize = 15;

	internal const int RosterNameSize = 18;

	internal const int RosterStateSize = 12;

	internal static MenuTint Background(double y)
	{
		return MenuTint.Blend(Top, Bottom, y);
	}
}
