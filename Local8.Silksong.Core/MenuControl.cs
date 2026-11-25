namespace Local8.Silksong.Core;

internal readonly struct MenuControl
{
	internal readonly string Id;

	internal readonly MenuBounds Bounds;

	internal readonly MenuControlKind Kind;

	internal readonly bool Scroll;

	internal MenuControl(string id, MenuBounds bounds, MenuControlKind kind, bool scroll)
	{
		Id = id;
		Bounds = bounds;
		Kind = kind;
		Scroll = scroll;
	}
}
