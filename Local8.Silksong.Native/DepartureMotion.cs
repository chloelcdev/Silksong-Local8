using System;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal readonly struct DepartureMotion
{
	internal readonly float Speed;

	internal readonly bool Sprinting;

	internal readonly bool Captured;

	internal DepartureMotion(float velocity, bool sprinting)
	{
		Speed = (PartyMath.Finite(velocity) ? Math.Abs(velocity) : 0f);
		Sprinting = sprinting;
		Captured = true;
	}

	internal RoomEntryPose Enter(RoomEntryPose anchor, int direction)
	{
		if (direction == 0)
		{
			return anchor;
		}
		float num = (Captured ? Speed : Math.Abs(anchor.Velocity.x));
		return new RoomEntryPose(anchor.Position, new Vector2((float)direction * num, anchor.Velocity.y), anchor.Grounded, direction > 0, Sprinting);
	}
}
