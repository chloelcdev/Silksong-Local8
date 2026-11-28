using System;

namespace Local8.Silksong.Core;

internal sealed class CameraFraming
{
	private CameraAnchor aimX;

	private CameraAnchor aimY;

	private CameraDampedAxis motionX;

	private CameraDampedAxis motionY;

	private CameraDampedAxis motionZoom;

	private CameraZoomDemand zoomDemand;

	private readonly CameraClusterFocus focus = new CameraClusterFocus();

	private readonly CameraProgressFocus progress = new CameraProgressFocus();

	private readonly CameraVelocityHint[] hints = new CameraVelocityHint[8];

	internal CameraPose Pose { get; private set; }

	internal bool Ready { get; private set; }

	internal int Visible { get; private set; }

	internal int Focus => focus.Anchor;

	internal int FocusChanges => focus.Changes;

	internal int FramingMask => focus.Mask;

	internal int ProgressLeader
	{
		get
		{
			if (!(progress.Leader.Session == Guid.Empty))
			{
				return progress.Leader.Slot;
			}
			return -1;
		}
	}

	internal int ProgressChanges => progress.Changes;

	internal double ZoomTarget => zoomDemand.Value;

	internal double AimX => aimX.Value;

	internal double AimY => aimY.Value;

	internal void Reset()
	{
		Ready = false;
		Pose = default;
		Visible = 0;
		aimX.Reset();
		aimY.Reset();
		zoomDemand.Reset();
		focus.Reset();
		progress.Reset();
		Array.Clear(hints, 0, hints.Length);
	}

	internal void Seed(CameraPose native)
	{
		if (native.Finite)
		{
			Pose = native;
			motionX.Reset(native.X);
			motionY.Reset(native.Y);
			motionZoom.Reset(native.Half);
			aimX.Reset();
			aimY.Reset();
			zoomDemand.Reset();
			Ready = true;
		}
	}

	internal CameraPose Step(CameraActor[] actors, int count, CameraPose native, CameraBox room, CameraLockBounds area, CameraFramingSettings settings, double delta, bool settling = false, CameraEntryPoint entry = default(CameraEntryPoint))
	{
		if (!native.Finite || !room.Finite || !PartyMath.Finite(settings.Aspect) || settings.Aspect < 0.1 || !PartyMath.Finite(settings.Normal) || settings.Normal <= 0.0 || !PartyMath.Finite(delta) || delta <= 0.0 || count < 1 || count > 8 || count > actors.Length)
		{
			return Pose;
		}
		for (int i = 0; i < count; i++)
		{
			if (!actors[i].Box.Finite || actors[i].Handle.Session == Guid.Empty || actors[i].Handle.Generation == 0 || (uint)actors[i].Handle.Slot >= 8u)
			{
				return Pose;
			}
		}
		if (!Ready)
		{
			Seed(native);
		}
		double num = Math.Min(delta, 0.15);
		for (int j = 0; j < count; j++)
		{
			hints[actors[j].Handle.Slot].Step(actors[j], num, settings.Stability);
		}
		double num2 = CameraFramingGeometry.RoomCap(room, settings.Normal, settings.Ratio, settings.Aspect);
		ActorHandle actorHandle = progress.Select(actors, count, entry, num, settings.Smooth);
		int mask = focus.Select(actors, count, room, Pose, num2, settings.Aspect, native, num, actorHandle);
		int num3 = Math.Max(1, (int)Math.Ceiling(num / 0.033333333333));
		double dt = num / (double)num3;
		for (int k = 0; k < num3; k++)
		{
			Integrate(actors, count, mask, native, room, area, settings, num2, dt, settling, actorHandle);
		}
		Visible = 0;
		for (int l = 0; l < count; l++)
		{
			if (CameraFramingGeometry.Contains(actors[l].Box, Pose.X, Pose.Y, Pose.Half, settings.Aspect))
			{
				Visible++;
			}
		}
		return Pose;
	}

	private void Integrate(CameraActor[] actors, int count, int mask, CameraPose native, CameraBox room, CameraLockBounds area, CameraFramingSettings settings, double cap, double dt, bool settling, ActorHandle leader)
	{
		double num = double.PositiveInfinity;
		double num2 = num;
		double num3 = double.NegativeInfinity;
		double num4 = num3;
		double num5 = num;
		double num6 = num;
		double num7 = num3;
		double num8 = num3;
		double num9 = 0.0;
		double num10 = 0.0;
		double num11 = 0.0;
		double num12 = 0.0;
		int num13 = 0;
		for (int i = 0; i < count; i++)
		{
			CameraActor cameraActor = actors[i];
			CameraBox box = cameraActor.Box;
			CameraVelocityHint cameraVelocityHint = hints[cameraActor.Handle.Slot];
			double val = PartyMath.Clamp(cameraVelocityHint.VX * 0.22, -5.0, 5.0);
			double val2 = PartyMath.Clamp(cameraVelocityHint.VY * 0.18, -4.0, 4.0);
			num5 = Math.Min(num5, box.MinX + Math.Min(0.0, val));
			num7 = Math.Max(num7, box.MaxX + Math.Max(0.0, val));
			num6 = Math.Min(num6, box.MinY + Math.Min(0.0, val2));
			num8 = Math.Max(num8, box.MaxY + Math.Max(0.0, val2));
			if ((mask & (1 << cameraActor.Handle.Slot)) != 0)
			{
				num = Math.Min(num, box.MinX);
				num3 = Math.Max(num3, box.MaxX);
				num2 = Math.Min(num2, box.MinY);
				num4 = Math.Max(num4, box.MaxY);
				num9 += cameraVelocityHint.VX;
				num10 += cameraVelocityHint.VY;
				num11 = Math.Max(num11, Math.Abs(cameraActor.VX));
				num12 = Math.Max(num12, Math.Abs(cameraActor.VY));
				num13++;
			}
		}
		if (num13 == 0)
		{
			return;
		}
		num9 /= (double)num13;
		num10 /= (double)num13;
		CameraBox box2 = new CameraBox(num, num3, num2, num4);
		double val3 = PartyMath.HalfHeight(num5, num7, num6, num8, settings.Aspect, settings.Normal, settings.Ratio, room.MaxX - room.MinX, room.MaxY - room.MinY, settings.MarginX, settings.MarginY);
		double target = (num + num3) * 0.5 + PartyMath.Clamp(num9 * 0.12, -1.8, 1.8);
		double target2 = (num2 + num4) * 0.5 + 1.0 + PartyMath.Clamp(num10 * 0.06, -0.6, 1.0);
		// Frame the group: aim at the middle of everyone being framed and only lean toward the progress
		// leader (LeaderBias). Snapping to the leader left the other player hugging the screen edge.
		for (int j = 0; j < count; j++)
		{
			if (actors[j].Handle == leader && (mask & (1 << leader.Slot)) != 0)
			{
				CameraActor cameraActor2 = actors[j];
				CameraVelocityHint cameraVelocityHint2 = hints[leader.Slot];
				double leadX = (cameraActor2.Box.MinX + cameraActor2.Box.MaxX) * 0.5 + PartyMath.Clamp(cameraVelocityHint2.VX * 0.12, -1.8, 1.8);
				double leadY = (cameraActor2.Box.MinY + cameraActor2.Box.MaxY) * 0.5 + 1.0 + PartyMath.Clamp(cameraVelocityHint2.VY * 0.06, -0.6, 1.0);
				target += (leadX - target) * settings.LeaderBias;
				// Lean only a third as much vertically: leaning up toward a player on a higher ledge pushed
				// the lower player (mid-jump over a pit) against the bottom edge.
				target2 += (leadY - target2) * settings.LeaderBias * 0.35;
				break;
			}
		}
		if (area.Active)
		{
			target = CameraFramingGeometry.LockTarget(target, num, num3, cap * settings.Aspect, area.MinX, area.MaxX);
			target2 = CameraFramingGeometry.LockTarget(target2, num2, num4, cap, area.MinY, area.MaxY);
		}
		double num14 = Math.Max(val3, Pose.Half);
		target = CameraFramingGeometry.AxisTarget(target, num, num3, num14 * settings.Aspect, room.MinX, room.MaxX, native.X);
		target2 = CameraFramingGeometry.AxisTarget(target2, num2, num4, num14, room.MinY, room.MaxY, native.Y);
		target = aimX.Step(target, 0.18 * settings.Stability);
		target2 = aimY.Step(target2, 0.28 * settings.Stability);
		if (settings.AuthoredY != 0.0)
		{
			target2 += settings.AuthoredY;
			if (area.Active)
			{
				target2 = CameraFramingGeometry.LockTarget(target2, num2, num4, cap, area.MinY, area.MaxY);
			}
			target2 = CameraFramingGeometry.AxisTarget(target2, num2, num4, num14, room.MinY, room.MaxY, native.Y);
		}
		double x = motionX.Step(target, settings.Smooth, dt, settling ? 22.0 : Math.Max(16.0, Math.Min(40.0, num11 + 4.0)));
		double y = motionY.Step(target2, settings.Smooth, dt, settling ? 22.0 : Math.Max(14.0, Math.Min(36.0, num12 + 4.0)));
		double num15 = CameraFramingGeometry.Required(box2, x, y, settings.Aspect);
		// Hard fit at the (lagging) camera position: keep at least half the comfort margin to the edge,
		// instead of letting a player reach the border before zooming out.
		double comfort = Math.Max(Math.Max(y - box2.MinY, box2.MaxY - y) + settings.MarginY * 0.8, (Math.Max(x - box2.MinX, box2.MaxX - x) + settings.MarginX * 0.5) / settings.Aspect);
		val3 = Math.Max(val3, Math.Min(cap, Math.Max(num15 + 0.45, comfort)));
		if (settling)
		{
			val3 = Math.Max(val3, Pose.Half);
		}
		double num16 = zoomDemand.Step(val3, num15, settings.Normal, cap, dt, settings.Stability);
		double num17 = motionZoom.Step(num16, (num16 > Pose.Half) ? 0.3 : 1.05, dt, settings.Normal * ((num16 > Pose.Half) ? 1.15 : 0.32));
		if (num17 < Pose.Half && num15 > num17 - 0.15)
		{
			num17 = Pose.Half;
		}
		double hi = CameraFramingGeometry.LegalHalf(x, y, room, settings.Aspect, settings.Normal, cap);
		num17 = PartyMath.Clamp(num17, settings.Normal, hi);
		motionZoom.Correct(num17);
		Pose = new CameraPose(x, y, num17);
	}
}
