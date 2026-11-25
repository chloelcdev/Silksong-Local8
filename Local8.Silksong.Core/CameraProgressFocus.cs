using System;

namespace Local8.Silksong.Core;

internal sealed class CameraProgressFocus
{
	private CameraEntryPoint entry;

	private ActorHandle leader;

	private ActorHandle pending;

	private double pendingTime;

	internal ActorHandle Leader => leader;

	internal int Changes { get; private set; }

	internal void Reset()
	{
		entry = default;
		leader = (pending = default);
		pendingTime = 0.0;
		Changes = 0;
	}

	private static double Distance(CameraActor actor, CameraEntryPoint origin)
	{
		double num = (actor.Box.MinX + actor.Box.MaxX) * 0.5 - origin.X;
		double num2 = (actor.Box.MinY + actor.Box.MaxY) * 0.5 - origin.Y;
		double num3 = Math.Max(Math.Abs(num), Math.Abs(num2));
		if (num3 == 0.0)
		{
			return 0.0;
		}
		double num4 = num / num3;
		double num5 = num2 / num3;
		return num3 * Math.Sqrt(num4 * num4 + num5 * num5);
	}

	internal ActorHandle Select(CameraActor[] actors, int count, CameraEntryPoint origin, double dt, double smooth)
	{
		if (!origin.Valid)
		{
			Reset();
			return default;
		}
		if (!entry.Same(origin))
		{
			Reset();
			entry = origin;
		}
		if (count <= 0 || count > 8 || count > actors.Length || !PartyMath.Finite(dt) || dt <= 0.0)
		{
			return leader;
		}
		int num = -1;
		int num2 = -1;
		double num3 = -1.0;
		for (int i = 0; i < count; i++)
		{
			CameraActor actor = actors[i];
			if (!actor.Box.Finite || actor.Handle.Session == Guid.Empty || actor.Handle.Generation == 0 || (uint)actor.Handle.Slot >= 8u)
			{
				continue;
			}
			double num4 = Distance(actor, origin);
			if (PartyMath.Finite(num4))
			{
				if (actor.Handle == leader)
				{
					num2 = i;
				}
				if (num4 > num3)
				{
					num3 = num4;
					num = i;
				}
			}
		}
		if (num < 0)
		{
			leader = (pending = default);
			pendingTime = 0.0;
			return default;
		}
		if (num2 < 0)
		{
			Commit(actors[num].Handle);
			return leader;
		}
		CameraBox box = actors[num2].Box;
		double num5 = Math.Max(0.5, Math.Max(box.MaxX - box.MinX, box.MaxY - box.MinY) * 0.5);
		if (actors[num].Handle == leader || num3 <= Distance(actors[num2], origin) + num5)
		{
			pending = default;
			pendingTime = 0.0;
			return leader;
		}
		if (pending != actors[num].Handle)
		{
			pending = actors[num].Handle;
			pendingTime = 0.0;
		}
		pendingTime += Math.Min(dt, 0.15);
		if (pendingTime + 1E-09 >= 2.0 * CameraFrameRules.Setting(smooth, 0.26, 0.08, 0.6))
		{
			Commit(pending);
		}
		return leader;
	}

	private void Commit(ActorHandle value)
	{
		if (value != leader)
		{
			leader = value;
			Changes++;
		}
		pending = default;
		pendingTime = 0.0;
	}
}
