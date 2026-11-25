using System;

namespace Local8.Silksong.Core;

internal readonly struct SilkHudState
{
	internal readonly SilkHudMode Mode;

	internal readonly int Value;

	internal readonly int Maximum;

	internal readonly float BindCost;

	internal bool Broken => Mode == SilkHudMode.Broken;

	internal bool Cursed => Mode == SilkHudMode.Cursed;

	internal bool BindLocked
	{
		get
		{
			if (!float.IsNaN(BindCost) && !float.IsInfinity(BindCost))
			{
				return BindCost > 10000f;
			}
			return true;
		}
	}

	internal bool CanBind
	{
		get
		{
			if (!BindLocked)
			{
				return (float)Value >= BindCost;
			}
			return false;
		}
	}

	internal SilkHudState(int value, int maximum, bool broken, bool ending, bool cursed, float bindCost)
	{
		Value = Math.Max(0, value);
		Maximum = Math.Max(1, maximum);
		Mode = (cursed ? SilkHudMode.Cursed : ((!broken || ending) ? SilkHudMode.Normal : SilkHudMode.Broken));
		BindCost = bindCost;
	}
}
