using System;

namespace Local8.Silksong.Core;

internal sealed class CameraFrameLease
{
	private CameraSample native;

	private CameraSample rendered;

	private bool captured;

	internal bool Owned { get; private set; }

	internal void Begin(CameraSample value)
	{
		if (!value.Finite)
		{
			throw new ArgumentException("Invalid native camera sample.", "value");
		}
		native = value;
		captured = true;
		Owned = false;
	}

	internal void Publish(CameraSample value)
	{
		if (!captured || !value.Finite)
		{
			throw new InvalidOperationException("Camera frame has no valid native baseline.");
		}
		rendered = value;
		Owned = true;
	}

	private static bool Same(double a, double b)
	{
		if (PartyMath.Finite(a) && PartyMath.Finite(b))
		{
			return Math.Abs(a - b) <= 1E-05 * Math.Max(1.0, Math.Max(Math.Abs(a), Math.Abs(b)));
		}
		return false;
	}

	private bool SamePosition(CameraSample value)
	{
		if (Same(value.X, rendered.X) && Same(value.Y, rendered.Y))
		{
			return Same(value.Z, rendered.Z);
		}
		return false;
	}

	internal bool Changed(CameraSample value)
	{
		if (Owned)
		{
			if (SamePosition(value))
			{
				return !Same(value.Lens, rendered.Lens);
			}
			return true;
		}
		return false;
	}

	internal CameraRestore Withdraw(CameraSample current, bool restorePosition)
	{
		bool flag = (Owned & restorePosition) && SamePosition(current);
		bool flag2 = Owned && Same(current.Lens, rendered.Lens);
		CameraSample value = new CameraSample(flag ? native.X : current.X, flag ? native.Y : current.Y, flag ? native.Z : current.Z, flag2 ? native.Lens : current.Lens);
		Clear();
		return new CameraRestore(value, flag, flag2);
	}

	internal void Clear()
	{
		Owned = (captured = false);
		native = (rendered = default);
	}
}
