namespace Local8.Silksong.Core;

internal static class PartyPanelLayout
{
	internal const int Width = 1200;

	internal const int Height = 850;

	internal static MenuBounds PartyMark => new MenuBounds(88.0, 36.0, 80.0, 60.0);

	internal static MenuBounds PartyCaption => new MenuBounds(54.0, 101.0, 148.0, 25.0);

	internal static MenuBounds Title => new MenuBounds(280.0, 24.0, 884.0, 44.0);

	internal static MenuBounds Ornament => new MenuBounds(622.0, 72.0, 200.0, 24.0);

	internal static MenuBounds Subtitle => new MenuBounds(290.0, 104.0, 590.0, 28.0);

	internal static MenuBounds GroupEquipment => new MenuBounds(916.0, 102.0, 246.0, 34.0);

	internal static MenuBounds Sidebar => new MenuBounds(24.0, 148.0, 232.0, 688.0);

	internal static MenuBounds PlayersLabel => new MenuBounds(42.0, 158.0, 194.0, 24.0);

	internal static MenuBounds SessionLabel => new MenuBounds(42.0, 630.0, 194.0, 24.0);

	internal static MenuBounds RemotePlay => new MenuBounds(34.0, 802.0, 212.0, 32.0);

	internal static MenuBounds Content => new MenuBounds(286.0, 155.0, 876.0, 572.0);

	internal static MenuBounds Status => new MenuBounds(296.0, 746.0, 854.0, 32.0);

	internal static MenuBounds Hint => new MenuBounds(296.0, 782.0, 854.0, 19.0);

	internal static MenuBounds Close => new MenuBounds(458.0, 810.0, 550.0, 32.0);

	internal static MenuBounds Player(int index)
	{
		if (index < 0 || index >= 8)
		{
			return default;
		}
		return new MenuBounds(34.0, 192 + index * 52, 212.0, 48.0);
	}

	internal static MenuBounds Session(int index)
	{
		if (index < 0 || index >= 4)
		{
			return default;
		}
		return new MenuBounds(34.0, 662 + index * 34, 212.0, 32.0);
	}
}
