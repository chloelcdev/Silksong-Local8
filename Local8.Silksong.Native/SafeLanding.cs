using System;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal class SafeLanding
{
	private readonly LocalSession session;

	private readonly RaycastHit2D[] hits = new RaycastHit2D[32];

	private readonly float[] floors = new float[32];

	private readonly Collider2D[] overlap = new Collider2D[128];

	private static readonly float[] Offsets = new float[9] { 1.25f, -1.25f, 2.5f, -2.5f, 3.75f, -3.75f, 5f, -5f, 0f };

	private static readonly FieldAccess.InstanceField<HeroController, float> ExtendedHazardDistance = FieldAccess.Instance<HeroController, float>("FIND_GROUND_POINT_DISTANCE_EXT");

	internal SafeLanding(LocalSession s)
	{
		session = s;
	}

	private bool Anchor(PlayerSlot target, PlayerSlot actor, bool allowSelf = false)
	{
		if ((allowSelf || target != actor) && session.IsCurrent(target) && target.Alive && target.Connected && !target.Suspended && !target.WaitingForExit && target.Hero.Body.simulated && target.Hero.cState.onGround && !target.Hero.cState.transitioning && !target.Hero.cState.hazardDeath && !target.Hero.cState.hazardRespawning && !target.Hero.cState.isInCutsceneMovement && (!target.Hero.controlReqlinquished || SharedWeakness.JoinAnchor(session, actor) == target) && !target.Data.atBench)
		{
			return !session.Rescue.IsGhost(target);
		}
		return false;
	}

	internal bool Near(PlayerSlot target, PlayerSlot actor, out Vector3 point, float preferredOffset = float.NaN)
	{
		point = default;
		if (!Anchor(target, actor))
		{
			return false;
		}
		if (PartyMath.Finite(preferredOffset) && Mathf.Abs(preferredOffset) <= 5.01f && TryOffset(target, actor, preferredOffset, out point))
		{
			return true;
		}
		for (int i = 0; i < Offsets.Length; i++)
		{
			if (TryOffset(target, actor, Offsets[(i + actor.Index) % Offsets.Length], out point))
			{
				return true;
			}
		}
		return false;
	}

	internal bool JoinPoint(PlayerSlot actor, out Vector3 point)
	{
		PlayerSlot playerSlot = SharedWeakness.JoinAnchor(session, actor);
		if (playerSlot != null)
		{
			return Near(playerSlot, actor, out point);
		}
		PlayerSlot[] slots = session.Slots;
		foreach (PlayerSlot playerSlot2 in slots)
		{
			if (playerSlot2 == actor || !session.IsCurrent(playerSlot2) || !playerSlot2.Alive || !playerSlot2.Connected || playerSlot2.Suspended || playerSlot2.WaitingForExit || session.Rescue.IsGhost(playerSlot2))
			{
				continue;
			}
			PartyRoomArrival arrival = session.Arrival;
			if ((arrival != null && arrival.Holds(playerSlot2)) || session.Transports.Has(playerSlot2))
			{
				continue;
			}
			if (Near(playerSlot2, actor, out point))
			{
				return true;
			}
			HeroControllerStates cState = playerSlot2.Hero.cState;
			if (!cState.transitioning && !cState.hazardDeath && !cState.hazardRespawning && !cState.isInCutsceneMovement && !playerSlot2.Data.isInventoryOpen && (playerSlot2.Data.atBench || (cState.onGround && playerSlot2.Hero.Body.simulated)))
			{
				for (int j = 0; j < Offsets.Length - 1; j++)
				{
					if (TryOffset(playerSlot2, actor, Offsets[(j + actor.Index - 1) % (Offsets.Length - 1)], out point))
					{
						return true;
					}
				}
			}
			if (session.Checkpoints.TrySupported(playerSlot2, out var point2) && ((Vector2)(point2 - playerSlot2.Hero.transform.position)).sqrMagnitude <= 64f && Supported(point2, actor))
			{
				point = point2;
				return true;
			}
		}
		point = default;
		return false;
	}

	internal bool RescueNear(PlayerSlot target, PlayerSlot actor, out Vector3 point, float preferred = float.NaN)
	{
		if (Near(target, actor, out point, preferred))
		{
			return true;
		}
		point = default;
		if (target == actor || !session.IsCurrent(target) || !target.Alive || !target.Connected || target.Suspended || !target.Hero.Body || !target.Hero.cState.onGround || target.Hero.cState.transitioning || target.Hero.cState.hazardDeath || target.Hero.cState.hazardRespawning || target.Hero.cState.isInCutsceneMovement || target.Hero.controlReqlinquished || target.Data.atBench || session.Rescue.IsGhost(target))
		{
			return false;
		}
		return TryOffset(target, actor, 0f, out point, null, shareFloor: true);
	}

	internal bool OffscreenReturnNear(PlayerSlot target, PlayerSlot actor, Func<Vector3, bool> inside, out Vector3 point)
	{
		if (!target.Data.atBench)
		{
			return InArea(target, actor, inside, out point);
		}
		for (int i = 0; i < Offsets.Length - 1; i++)
		{
			if (TryOffset(target, actor, Offsets[(i + actor.Index) % (Offsets.Length - 1)], out point, inside))
			{
				return true;
			}
		}
		point = default;
		return false;
	}

	internal bool InArea(PlayerSlot target, PlayerSlot actor, Func<Vector3, bool> inside, out Vector3 point)
	{
		point = default;
		if (!Anchor(target, actor, allowSelf: true))
		{
			return false;
		}
		for (int i = 0; i < 16; i++)
		{
			int num = (i + actor.Index) % 16;
			float dx = (float)(num / 2 + 1) * 1.25f * (float)((num % 2 == 0) ? 1 : (-1));
			if (TryOffset(target, actor, dx, out point, inside))
			{
				return true;
			}
		}
		return TryOffset(target, actor, 0f, out point, inside, shareFloor: true);
	}

	internal bool BenchPoint(PlayerSlot native, PlayerSlot actor, float offset, out Vector3 point)
	{
		point = default;
		if (session.IsCurrent(native) && native.Ready && (bool)native.Hero && native.Data.atBench)
		{
			return TryOffset(native, actor, offset, out point, null, shareFloor: true);
		}
		return false;
	}

	private bool TryOffset(PlayerSlot target, PlayerSlot actor, float dx, out Vector3 point, Func<Vector3, bool>? inside = null, bool shareFloor = false)
	{
		point = default;
		Vector3 position = target.Hero.transform.position;
		Shape(actor, out var size, out var offset);
		float num = position.x + dx;
		int num2 = Physics2D.RaycastNonAlloc(new Vector2(num + offset.x, position.y + 2f), Vector2.down, hits, 7f, 8448);
		if (num2 >= hits.Length)
		{
			return false;
		}
		int num3 = 0;
		for (int i = 0; i < num2; i++)
		{
			if (Ground(hits[i]))
			{
				floors[num3++] = hits[i].point.y;
			}
		}
		Shape(target, out var size2, out var offset2);
		double feet = position.y + offset2.y - size2.y * 0.5f;
		for (int j = 0; j < num3; j++)
		{
			int num4 = LandingSpace.NearestFloor(floors, num3, feet);
			if (num4 < 0)
			{
				break;
			}
			float num5 = floors[num4];
			for (int k = 0; k < num3; k++)
			{
				if (Mathf.Abs(floors[k] - num5) < 0.01f)
				{
					floors[k] = float.NaN;
				}
			}
			point = new Vector3(num, (float)PartyMath.LandingHeight(num5, size.y, offset.y), position.z);
			if ((inside != null && !inside(point)) || !Supported(point, actor, shareFloor))
			{
				continue;
			}
			Vector2 vector = (Vector2)position + offset2;
			Vector2 vector2 = (Vector2)point + offset - vector;
			float magnitude = vector2.magnitude;
			if (magnitude < 0.01f)
			{
				return true;
			}
			num2 = Physics2D.RaycastNonAlloc(vector, vector2 / magnitude, hits, magnitude, 8448);
			if (num2 >= hits.Length)
			{
				continue;
			}
			bool flag = false;
			for (int l = 0; l < num2; l++)
			{
				if ((bool)hits[l].collider && !hits[l].collider.isTrigger)
				{
					flag = true;
					break;
				}
			}
			if (!flag)
			{
				return true;
			}
		}
		return false;
	}

	private static bool Ground(RaycastHit2D hit)
	{
		if ((bool)hit.collider && !hit.collider.isTrigger && hit.normal.y > 0.65f)
		{
			return !hit.collider.GetComponentInParent<DamageHero>();
		}
		return false;
	}

	internal void Shape(PlayerSlot actor, out Vector2 size, out Vector2 offset)
	{
		HeroController heroController = (actor.Hero ? actor.Hero : session.Primary.Hero);
		BoxCollider2D boxCollider2D = (heroController ? heroController.GetComponent<BoxCollider2D>() : null);
		if ((bool)boxCollider2D)
		{
			Vector3 lossyScale = boxCollider2D.transform.lossyScale;
			size = new Vector2(Mathf.Abs(boxCollider2D.size.x * lossyScale.x), Mathf.Abs(boxCollider2D.size.y * lossyScale.y));
			offset = boxCollider2D.transform.TransformPoint(boxCollider2D.offset) - heroController.transform.position;
			if (size.x > 0.05f && size.y > 0.05f && PartyMath.Finite(size.x) && PartyMath.Finite(size.y) && PartyMath.Finite(offset.x) && PartyMath.Finite(offset.y))
			{
				return;
			}
		}
		size = new Vector2(0.72f, 2.15f);
		offset = new Vector2(0f, -0.25f);
	}

	internal bool Clear(Vector3 point, PlayerSlot actor, bool shareFloor = false, float padding = 0.04f, bool standingContact = false)
	{
		if (!PartyMath.Finite(padding) || padding < 0f || !PartyMath.Finite(point.x) || !PartyMath.Finite(point.y) || point.x < 0.6f || point.x > session.Manager.sceneWidth - 0.6f || point.y < 0.6f || point.y > session.Manager.sceneHeight - 0.6f)
		{
			return false;
		}
		Shape(actor, out var size, out var offset);
		Vector2 point2 = (Vector2)point + offset;
		if (point2.x - size.x * 0.5f < 0.02f || point2.x + size.x * 0.5f > session.Manager.sceneWidth - 0.02f || point2.y - size.y * 0.5f < 0.02f || point2.y + size.y * 0.5f > session.Manager.sceneHeight - 0.02f)
		{
			return false;
		}
		if (!shareFloor)
		{
			PlayerSlot[] slots = session.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				if (playerSlot != actor && playerSlot.Requested && (playerSlot.Ready || playerSlot.Initializing) && (bool)playerSlot.Hero && session.IsCurrent(playerSlot) && !playerSlot.Down && !playerSlot.WaitingForExit && !session.Rescue.IsGhost(playerSlot))
				{
					Shape(playerSlot, out var size2, out var offset2);
					Vector2 vector = (Vector2)playerSlot.Hero.transform.position + offset2;
					if (LandingSpace.Overlaps(point2.x, point2.y, size.x, size.y, vector.x, vector.y, size2.x, size2.y))
					{
						return false;
					}
				}
			}
		}
		int num = Physics2D.OverlapBox(point2, size + new Vector2(padding, padding), 0f, new ContactFilter2D
		{
			useTriggers = true
		}, overlap);
		if (num >= overlap.Length)
		{
			return false;
		}
		for (int j = 0; j < num; j++)
		{
			Collider2D collider2D = overlap[j];
			if ((bool)collider2D && session.Resolve(collider2D) == null)
			{
				if ((bool)collider2D.GetComponentInParent<DamageHero>())
				{
					return false;
				}
				if (!standingContact && !collider2D.isTrigger && (0x2100 & (1 << collider2D.gameObject.layer)) != 0)
				{
					return false;
				}
			}
		}
		if (standingContact)
		{
			Vector2 size3 = FlightSize(size, Physics2D.defaultContactOffset);
			num = Physics2D.OverlapBox(point2, size3, 0f, new ContactFilter2D
			{
				useTriggers = false
			}, overlap);
			if (num >= overlap.Length)
			{
				return false;
			}
			for (int k = 0; k < num; k++)
			{
				Collider2D collider2D2 = overlap[k];
				if ((bool)collider2D2 && session.Resolve(collider2D2) == null && !collider2D2.isTrigger && (0x2100 & (1 << collider2D2.gameObject.layer)) != 0)
				{
					return false;
				}
			}
		}
		return true;
	}

	internal bool Flight(Vector3 from, Vector3 to, PlayerSlot actor)
	{
		Shape(actor, out var size, out var offset);
		Vector2 point = (Vector2)to + offset;
		if (!PartyMath.Finite(from.x) || !PartyMath.Finite(from.y) || !PartyMath.Finite(to.x) || !PartyMath.Finite(to.y) || point.x - size.x * 0.5f < 0.02f || point.x + size.x * 0.5f > session.Manager.sceneWidth - 0.02f || point.y - size.y * 0.5f < 0.02f || point.y + size.y * 0.5f > session.Manager.sceneHeight - 0.02f)
		{
			return false;
		}
		size = FlightSize(size, Physics2D.defaultContactOffset);
		if (size.x <= 0f || size.y <= 0f)
		{
			return false;
		}
		int num = Physics2D.OverlapBox(point, size, 0f, new ContactFilter2D
		{
			useTriggers = true
		}, overlap);
		if (num >= overlap.Length)
		{
			return false;
		}
		for (int i = 0; i < num; i++)
		{
			if (FlightObstacle(overlap[i]))
			{
				return false;
			}
		}
		Vector2 vector = to - from;
		float magnitude = vector.magnitude;
		if (magnitude < 0.001f)
		{
			return true;
		}
		int num2 = Physics2D.BoxCast((Vector2)from + offset, size, 0f, vector / magnitude, new ContactFilter2D
		{
			useTriggers = true
		}, hits, magnitude);
		if (num2 >= hits.Length)
		{
			return false;
		}
		for (int j = 0; j < num2; j++)
		{
			if (FlightObstacle(hits[j].collider))
			{
				return false;
			}
		}
		return true;
	}

	internal static Vector2 FlightSize(Vector2 size, float contactOffset)
	{
		if (!PartyMath.Finite(size.x) || !PartyMath.Finite(size.y) || size.x <= 0f || size.y <= 0f || !PartyMath.Finite(contactOffset))
		{
			return Vector2.zero;
		}
		float num = Mathf.Clamp(contactOffset, 0f, Mathf.Min(size.x, size.y) * 0.1f);
		return size - new Vector2(2f * num, 2f * num);
	}

	private bool FlightObstacle(Collider2D c)
	{
		if (!c || session.Resolve(c) != null)
		{
			return false;
		}
		if (!c.GetComponentInParent<DamageHero>())
		{
			if (!c.isTrigger)
			{
				return (0x2100 & (1 << c.gameObject.layer)) != 0;
			}
			return false;
		}
		return true;
	}

	internal bool Hazard(Vector3 marker, PlayerSlot actor, out Vector3 point)
	{
		point = default;
		float num = ExtendedHazardDistance.Get(actor.Hero);
		if (!PartyMath.Finite(marker.x) || !PartyMath.Finite(marker.y) || !PartyMath.Finite(num) || num <= 0f)
		{
			return false;
		}
		if (!Helper.IsRayHittingNoTriggers(marker, Vector2.down, num, 8448, out var closestHit) || !Ground(closestHit))
		{
			return false;
		}
		Shape(actor, out var size, out var offset);
		Vector2 point2 = closestHit.point;
		point = HazardPoint(point2, size.y, offset.y, actor.Hero.transform.position.z);
		if (Clear(point, actor, shareFloor: true, 0f))
		{
			return Foot(point.x + offset.x, point.y + offset.y - size.y * 0.5f);
		}
		return false;
	}

	internal static Vector3 HazardPoint(Vector2 floor, float height, float offset, float depth)
	{
		return new Vector3(floor.x, floor.y + height * 0.5f - offset + 0.01f, depth);
	}

	internal virtual bool Standing(Vector3 point, PlayerSlot actor)
	{
		if (!Clear(point, actor, shareFloor: true, 0f, standingContact: true))
		{
			return false;
		}
		Shape(actor, out var size, out var offset);
		return Foot(point.x + offset.x, point.y + offset.y - size.y * 0.5f);
	}

	internal bool Checkpoint(PlayerSlot actor, out Vector3 point)
	{
		point = Position(actor);
		return Standing(point, actor);
	}

	internal bool FestivalSupport(PlayerSlot actor, Vector3 position, out float floor)
	{
		Shape(actor, out var size, out var offset);
		float num = Feet(position, size, offset);
		return ReadFestivalFloor(position.x + offset.x, num + 0.16f, 0.34f, out floor);
	}

	internal float FestivalFeet(PlayerSlot actor, Vector3 position)
	{
		Shape(actor, out var size, out var offset);
		return Feet(position, size, offset);
	}

	private static float Feet(Vector3 position, Vector2 size, Vector2 offset)
	{
		return position.y + offset.y - size.y * 0.5f;
	}

	internal bool FestivalPoint(PlayerSlot actor, Vector3 anchor, float x, float floor, out Vector3 point)
	{
		Shape(actor, out var size, out var offset);
		point = HazardPoint(new Vector2(x, floor), size.y, offset.y, anchor.z);
		if (!Standing(point, actor))
		{
			return false;
		}
		float num = x + offset.x;
		float num2 = size.x * 0.29f;
		if (ReadFestivalFloor(num - num2, floor + 0.13f, 0.26f, out var floor2))
		{
			return ReadFestivalFloor(num + num2, floor + 0.13f, 0.26f, out floor2);
		}
		return false;
	}

	private bool ReadFestivalFloor(float x, float top, float distance, out float floor)
	{
		floor = float.NegativeInfinity;
		int num = Physics2D.RaycastNonAlloc(new Vector2(x, top), Vector2.down, hits, distance, 8448);
		if (num >= hits.Length)
		{
			return false;
		}
		for (int i = 0; i < num; i++)
		{
			if (Ground(hits[i]))
			{
				floor = Mathf.Max(floor, hits[i].point.y);
			}
		}
		return PartyMath.Finite(floor);
	}

	internal virtual Vector3 Position(PlayerSlot actor)
	{
		return actor.Hero.transform.position;
	}

	internal bool Supported(Vector3 point, PlayerSlot actor, bool shareFloor = false)
	{
		if (!Clear(point, actor, shareFloor))
		{
			return false;
		}
		Shape(actor, out var size, out var offset);
		float feet = point.y + offset.y - size.y * 0.5f;
		float num = point.x + offset.x;
		if (Foot(num, feet) && Foot(num - size.x * 0.35f, feet))
		{
			return Foot(num + size.x * 0.35f, feet);
		}
		return false;
	}

	private bool Foot(float x, float feet)
	{
		int num = Physics2D.RaycastNonAlloc(new Vector2(x, feet + 0.04f), Vector2.down, hits, 0.28f, 8448);
		if (num >= hits.Length)
		{
			return false;
		}
		for (int i = 0; i < num; i++)
		{
			if (Ground(hits[i]))
			{
				return true;
			}
		}
		return false;
	}
}
