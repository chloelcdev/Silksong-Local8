using System;

namespace Local8.Silksong.Core;

internal sealed class CameraBodyEnvelope
{
	private ActorHandle handle;

	private CameraBox local;

	private bool ready;

	internal bool Current(ActorHandle value)
	{
		if (ready)
		{
			return handle == value;
		}
		return false;
	}

	internal void Reset()
	{
		ready = false;
		handle = default;
		local = default;
	}

	internal bool Capture(ActorHandle value, double x, double y, CameraBox bounds)
	{
		if (Current(value))
		{
			return true;
		}
		if (value.Session == Guid.Empty || value.Generation == 0 || (uint)value.Slot >= 8u || !PartyMath.Finite(x) || !PartyMath.Finite(y) || !bounds.Finite)
		{
			return false;
		}
		CameraBox cameraBox = new CameraBox(bounds.MinX - x, bounds.MaxX - x, bounds.MinY - y, bounds.MaxY - y);
		if (!cameraBox.Finite)
		{
			return false;
		}
		local = cameraBox;
		handle = value;
		ready = true;
		return true;
	}

	internal CameraBox At(double x, double y)
	{
		if (!ready || !PartyMath.Finite(x) || !PartyMath.Finite(y))
		{
			return default;
		}
		return new CameraBox(x + local.MinX, x + local.MaxX, y + local.MinY, y + local.MaxY);
	}
}
