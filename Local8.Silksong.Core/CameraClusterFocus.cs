using System;

namespace Local8.Silksong.Core;

internal sealed class CameraClusterFocus
{
	private ActorHandle anchor;

	private int pending;

	private double pendingTime;

	internal int Mask { get; private set; }

	internal int Anchor
	{
		get
		{
			if (!(anchor.Session == Guid.Empty))
			{
				return anchor.Slot;
			}
			return -1;
		}
	}

	internal int Changes { get; private set; }

	internal void Reset()
	{
		anchor = default;
		int num = (Changes = 0);
		Mask = (pending = num);
		pendingTime = 0.0;
	}

	private static int Count(int value)
	{
		int num = 0;
		while (value != 0)
		{
			value &= value - 1;
			num++;
		}
		return num;
	}

	private static int At(CameraActor[] actors, int count, double x, double y, double half, double aspect)
	{
		int num = 0;
		for (int i = 0; i < count; i++)
		{
			if (CameraFramingGeometry.Contains(actors[i].Box, x, y, half, aspect, 0.35))
			{
				num |= 1 << actors[i].Handle.Slot;
			}
		}
		return num;
	}

	internal int Select(CameraActor[] actors, int count, CameraBox room, CameraPose pose, double half, double aspect, CameraPose native, double dt, ActorHandle preferred = default(ActorHandle))
	{
		int num = 0;
		bool flag = false;
		double num2 = double.PositiveInfinity;
		double num3 = double.NegativeInfinity;
		double num4 = num2;
		double num5 = num3;
		for (int i = 0; i < count; i++)
		{
			CameraActor cameraActor = actors[i];
			num |= 1 << cameraActor.Handle.Slot;
			flag |= cameraActor.Handle == anchor;
			num2 = Math.Min(num2, cameraActor.Box.MinX);
			num3 = Math.Max(num3, cameraActor.Box.MaxX);
			num4 = Math.Min(num4, cameraActor.Box.MinY);
			num5 = Math.Max(num5, cameraActor.Box.MaxY);
		}
		if (!flag)
		{
			anchor = default;
		}
		bool flag2 = false;
		for (int j = 0; j < count; j++)
		{
			if (actors[j].Handle == preferred)
			{
				anchor = preferred;
				flag2 = true;
				break;
			}
		}
		double x = CameraFramingGeometry.AxisTarget((num2 + num3) * 0.5, num2, num3, half * aspect, room.MinX, room.MaxX, native.X);
		double y = CameraFramingGeometry.AxisTarget((num4 + num5) * 0.5, num4, num5, half, room.MinY, room.MaxY, native.Y);
		if (At(actors, count, x, y, half, aspect) == num)
		{
			pending = 0;
			pendingTime = 0.0;
			Commit(num, actors, count, pose);
			return Mask;
		}
		int num6 = 0;
		int num7 = 0;
		int num8 = -1;
		int num9 = -1;
		int num10 = -1;
		int num11 = -1;
		double num12 = double.PositiveInfinity;
		double num13 = num12;
		for (int k = 0; k < count * 2 + 1; k++)
		{
			for (int l = 0; l < count * 2 + 1; l++)
			{
				double desired;
				if (k == count * 2)
				{
					desired = pose.X;
				}
				else
				{
					desired = ((k % 2 == 0) ? (actors[k / 2].Box.MinX + half * aspect - 0.35) : (actors[k / 2].Box.MaxX - half * aspect + 0.35));
				}
				double desired2;
				if (l == count * 2)
				{
					desired2 = pose.Y;
				}
				else
				{
					desired2 = ((l % 2 == 0) ? (actors[l / 2].Box.MinY + half - 0.35) : (actors[l / 2].Box.MaxY - half + 0.35));
				}
				desired = CameraFrameRules.Center(desired, room.MinX, room.MaxX, half * aspect, native.X);
				desired2 = CameraFrameRules.Center(desired2, room.MinY, room.MaxY, half, native.Y);
				int num14 = At(actors, count, desired, desired2, half, aspect);
				int num15 = Count(num14);
				int num16 = Count(num14 & Mask);
				double num17 = (desired - pose.X) * (desired - pose.X) + (desired2 - pose.Y) * (desired2 - pose.Y);
				if (num15 > num8 || (num15 == num8 && (num16 > num10 || (num16 == num10 && num17 < num12))))
				{
					num6 = num14;
					num8 = num15;
					num10 = num16;
					num12 = num17;
				}
				if (anchor.Session != Guid.Empty && (num14 & (1 << anchor.Slot)) != 0 && (num15 > num9 || (num15 == num9 && (num16 > num11 || (num16 == num11 && num17 < num13)))))
				{
					num7 = num14;
					num9 = num15;
					num11 = num16;
					num13 = num17;
				}
			}
		}
		int num18 = ((num7 != 0) ? num7 : num6);
		if (!flag2 && num7 != 0 && num8 > num9)
		{
			if (pending != num6)
			{
				pending = num6;
				pendingTime = 0.0;
			}
			pendingTime += dt;
			if (pendingTime >= 0.75)
			{
				num18 = num6;
			}
		}
		else
		{
			pending = 0;
			pendingTime = 0.0;
		}
		if (num18 == 0)
		{
			double num19 = double.PositiveInfinity;
			for (int m = 0; m < count; m++)
			{
				CameraBox box = actors[m].Box;
				double num20 = (box.MinX + box.MaxX) * 0.5 - pose.X;
				double num21 = (box.MinY + box.MaxY) * 0.5 - pose.Y;
				double num22 = num20 * num20 + num21 * num21;
				if (num22 < num19)
				{
					num19 = num22;
					num18 = 1 << actors[m].Handle.Slot;
				}
			}
		}
		Commit(num18, actors, count, pose);
		return Mask;
	}

	private void Commit(int selected, CameraActor[] actors, int count, CameraPose pose)
	{
		if (Mask != selected)
		{
			Mask = selected;
			Changes++;
		}
		for (int i = 0; i < count; i++)
		{
			if (actors[i].Handle == anchor && (selected & (1 << anchor.Slot)) != 0)
			{
				return;
			}
		}
		double num = double.PositiveInfinity;
		anchor = default;
		for (int j = 0; j < count; j++)
		{
			if ((selected & (1 << actors[j].Handle.Slot)) != 0)
			{
				CameraBox box = actors[j].Box;
				double num2 = (box.MinX + box.MaxX) * 0.5 - pose.X;
				double num3 = (box.MinY + box.MaxY) * 0.5 - pose.Y;
				double num4 = num2 * num2 + num3 * num3;
				if (num4 < num)
				{
					num = num4;
					anchor = actors[j].Handle;
				}
			}
		}
	}
}
