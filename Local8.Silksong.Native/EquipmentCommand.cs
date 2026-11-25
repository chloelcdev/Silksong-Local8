namespace Local8.Silksong.Native;

internal readonly struct EquipmentCommand
{
	internal readonly int Move;

	internal readonly int Page;

	internal readonly int Across;

	internal readonly bool Submit;

	internal readonly bool Cancel;

	internal readonly bool Inspect;

	internal readonly bool Crest;

	internal readonly bool Close;

	internal bool Any
	{
		get
		{
			if (Move == 0 && Page == 0 && Across == 0 && !Submit && !Cancel && !Inspect && !Crest)
			{
				return Close;
			}
			return true;
		}
	}

	internal EquipmentCommand(int move, int page, bool submit, bool cancel, bool inspect, int across = 0, bool crest = false, bool close = false)
	{
		Move = move;
		Page = page;
		Across = across;
		Submit = submit;
		Cancel = cancel;
		Inspect = inspect;
		Crest = crest;
		Close = close;
	}
}
