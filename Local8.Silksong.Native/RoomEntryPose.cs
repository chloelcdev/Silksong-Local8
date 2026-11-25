using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal readonly struct RoomEntryPose
{
	internal readonly Vector3 Position;

	internal readonly Vector2 Velocity;

	internal readonly bool Grounded;

	internal readonly bool FacingRight;

	internal readonly bool Sprinting;

	internal bool Valid
	{
		get
		{
			if (PartyMath.Finite(Position.x) && PartyMath.Finite(Position.y) && PartyMath.Finite(Position.z) && PartyMath.Finite(Velocity.x))
			{
				return PartyMath.Finite(Velocity.y);
			}
			return false;
		}
	}

	internal RoomEntryPose(Vector3 position, Vector2 velocity, bool grounded, bool facingRight, bool sprinting = false)
	{
		Position = position;
		Velocity = velocity;
		Grounded = grounded;
		FacingRight = facingRight;
		Sprinting = sprinting;
	}
}
