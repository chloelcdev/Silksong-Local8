using System;

namespace Local8.Silksong.Core;

internal struct CameraVelocityHint
{
	private ActorHandle handle;

	private double x;

	private double y;

	private double stillX;

	private double stillY;

	private bool ready;

	internal double VX { get; private set; }

	internal double VY { get; private set; }

	internal void Step(CameraActor actor, double dt, double stability)
	{
		double num = (actor.Box.MinX + actor.Box.MaxX) * 0.5;
		double num2 = (actor.Box.MinY + actor.Box.MaxY) * 0.5;
		if (!ready || handle != actor.Handle)
		{
			handle = actor.Handle;
			x = num;
			y = num2;
			stillX = (stillY = 0.0);
			VX = actor.VX;
			VY = actor.VY;
			ready = true;
		}
		stillX = ((Math.Abs(num - x) < 0.001) ? Math.Min(1.0, stillX + dt) : 0.0);
		stillY = ((Math.Abs(num2 - y) < 0.001) ? Math.Min(1.0, stillY + dt) : 0.0);
		x = num;
		y = num2;
		double num3 = ((stillX >= 0.12) ? 0.0 : actor.VX);
		double num4 = ((stillY >= 0.12) ? 0.0 : actor.VY);
		double num5 = 0.4 * stability;
		if (Math.Abs(num3) < num5)
		{
			num3 = 0.0;
		}
		if (Math.Abs(num4) < num5)
		{
			num4 = 0.0;
		}
		double num6 = ((stability <= 0.0) ? 1.0 : (1.0 - Math.Exp((0.0 - dt) / (0.08 + 0.08 * stability))));
		VX += (PartyMath.Clamp(num3, -60.0, 60.0) - VX) * num6;
		VY += (PartyMath.Clamp(num4, -60.0, 60.0) - VY) * num6;
		if (Math.Abs(VX) < 0.001)
		{
			VX = 0.0;
		}
		if (Math.Abs(VY) < 0.001)
		{
			VY = 0.0;
		}
	}
}
