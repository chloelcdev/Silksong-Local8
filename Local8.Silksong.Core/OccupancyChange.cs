namespace Local8.Silksong.Core;

internal readonly struct OccupancyChange
{
	internal readonly int Before;

	internal readonly int After;

	internal bool BecameOccupied
	{
		get
		{
			if (Before == 0)
			{
				return After > 0;
			}
			return false;
		}
	}

	internal bool BecameEmpty
	{
		get
		{
			if (Before > 0)
			{
				return After == 0;
			}
			return false;
		}
	}

	internal OccupancyChange(int before, int after)
	{
		Before = before;
		After = after;
	}
}
