namespace Local8.Silksong.Native;

internal readonly struct PanelCommand
{
	internal readonly int X;

	internal readonly int Y;

	internal readonly int Page;

	internal readonly bool Submit;

	internal readonly bool Cancel;

	internal readonly float Scroll;

	internal bool Any
	{
		get
		{
			if (X == 0 && Y == 0 && !Submit && !Cancel && Page == 0)
			{
				return Scroll != 0f;
			}
			return true;
		}
	}

	internal PanelCommand(int x, int y, bool submit, bool cancel, int page, float scroll)
	{
		X = x;
		Y = y;
		Submit = submit;
		Cancel = cancel;
		Page = page;
		Scroll = scroll;
	}
}
