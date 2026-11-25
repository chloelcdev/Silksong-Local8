using System;
using GlobalEnums;
using Local8.Silksong.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Local8.Silksong.Native;

internal class RoomArrivalWorld
{
	private readonly LocalSession s;

	private static readonly FieldAccess.InstanceField<HeroController, TransitionPoint?> EntryGate = FieldAccess.Instance<HeroController, TransitionPoint>("<sceneEntryGate>k__BackingField");

	private static readonly FieldAccess.InstanceField<HeroController, HeroAnimationController> Animation = FieldAccess.Instance<HeroController, HeroAnimationController>("animCtrl");

	private static readonly FieldAccess.InstanceField<TransitionPoint, PlayMakerFSM?> CustomEntry = FieldAccess.Instance<TransitionPoint, PlayMakerFSM>("customEntryFSM");

	private static readonly FieldAccess.InstanceField<HeroController, bool> SuperJump = FieldAccess.Instance<HeroController, bool>("exitedSuperDashing");

	private static readonly FieldAccess.InstanceField<HeroController, bool> Quake = FieldAccess.Instance<HeroController, bool>("exitedQuake");

	private static readonly FieldAccess.InstanceField<HeroController, bool> SkipInput = FieldAccess.Instance<HeroController, bool>("enterWithoutInput");

	private static readonly Action<HeroController, ActorStates> SetState = FieldAccess.OpenMethod<Action<HeroController, ActorStates>>(typeof(HeroController), "SetState", new Type[1] { typeof(ActorStates) });

	internal virtual (int Handle, string Name) Scene
	{
		get
		{
			Scene activeScene = SceneManager.GetActiveScene();
			return (Handle: activeScene.handle, Name: activeScene.name);
		}
	}

	internal virtual SceneLoad? Load => s.Manager.LastSceneLoad;

	internal virtual bool Loading => s.Manager.IsInSceneTransition;

	internal virtual bool Ready
	{
		get
		{
			if (s.Manager.HasFinishedEnteringScene && s.Manager.IsGameplayScene() && !s.Manager.IsInSceneTransition)
			{
				return s.Manager.GameState == GameState.PLAYING;
			}
			return false;
		}
	}

	internal virtual bool Paused
	{
		get
		{
			if (!s.Manager.isPaused)
			{
				return s.PanelOpen;
			}
			return true;
		}
	}

	internal virtual bool CanFollow
	{
		get
		{
			GameManager manager = s.Manager;
			PlayerSlot primary = s.Primary;
			HeroController hero = primary.Hero;
			bool flag = manager.IsGameplayScene();
			if (flag)
			{
				GameState gameState = manager.GameState;
				bool flag2 = (uint)(gameState - 3) <= 1u;
				flag = flag2;
			}
			if (flag && !manager.RespawningHero && !GameManager.SuppressRegainControl && !s.Death.Active && !s.Recovery.Active(primary) && !s.Rescue.IsGhost(primary) && !s.Transports.Busy && !primary.Down && !hero.cState.dead && !hero.cState.hazardDeath && !hero.cState.hazardRespawning && !hero.cState.isInCutsceneMovement && !primary.Data.atBench && !primary.Data.isInventoryOpen && !SuperJump.Get(hero) && !Quake.Get(hero) && !SkipInput.Get(hero) && !SharedWeakness.Active(s) && !NativeCinematics.Any(s) && !CinematicRestoration.AnyActive(s))
			{
				if ((bool)GameCameras.SilentInstance)
				{
					return !GameCameras.SilentInstance.IsInCinematic;
				}
				return true;
			}
			return false;
		}
	}

	internal RoomArrivalWorld(LocalSession session)
	{
		s = session;
	}

	internal virtual bool StandardGate(TransitionPoint gate)
	{
		bool flag = (bool)gate && gate.gameObject.scene == SceneManager.GetActiveScene() && !gate.customFade && !CustomEntry.Get(gate);
		if (flag)
		{
			GatePosition gatePosition = gate.GetGatePosition();
			bool flag2 = (uint)gatePosition <= 4u;
			flag = flag2;
		}
		return flag;
	}

	internal virtual bool AtGate(TransitionPoint gate)
	{
		if ((bool)gate)
		{
			return (object)EntryGate.Get(s.Primary.Hero) == gate;
		}
		return false;
	}

	internal virtual int EntryDirection(TransitionPoint gate)
	{
		if (gate.isADoor)
		{
			return 0;
		}
		return gate.GetGatePosition() switch
		{
			GatePosition.left => 1, 
			GatePosition.right => -1, 
			_ => 0, 
		};
	}

	internal virtual DepartureMotion Departure(PlayerSlot player)
	{
		HeroController hero = player.Hero;
		if (!hero || !hero.Body || hero.cState == null)
		{
			return default;
		}
		return new DepartureMotion(hero.Body.linearVelocity.x, NativeLocomotion.SprintDeparture(hero));
	}

	internal virtual RoomEntryPose LeaderPose()
	{
		HeroController hero = s.Primary.Hero;
		return new RoomEntryPose(hero.transform.position, hero.Body.linearVelocity, hero.cState.onGround, hero.cState.facingRight);
	}

	internal virtual bool Exists(GameObject? body)
	{
		return body;
	}

	internal virtual GameObject? Prepare()
	{
		return s.PrepareBody();
	}

	internal virtual void Destroy(GameObject body)
	{
		UnityEngine.Object.Destroy(body);
	}

	internal virtual void Activate(PlayerSlot p, GameObject stage, Vector3 point)
	{
		s.ActivateBody(p, stage, point, arriving: true);
	}

	internal virtual void Retire(PlayerSlot p)
	{
		s.RetireBody(p);
	}

	internal virtual void Error(PlayerSlot p, string phase, Exception e)
	{
		s.ReportArrivalError(p, phase, e);
	}

	internal virtual float Offset(PlayerSlot p, RoomEntryPose pose)
	{
		s.Landing.Shape(p, out var size, out var _);
		float num = (size.x + 0.1f) * (float)((p.Index + 1) / 2) * (float)((p.Index % 2 != 0) ? 1 : (-1));
		Vector3 point = new Vector3(pose.Position.x + num, pose.Position.y, pose.Position.z);
		if (!s.Landing.Clear(point, p, shareFloor: false, 0f, standingContact: true) || !Space(p, pose.Position, point))
		{
			return 0f;
		}
		return num;
	}

	internal virtual bool Space(PlayerSlot p, Vector3 from, Vector3 point)
	{
		return s.Landing.Flight(from, point, p);
	}

	internal virtual bool InPassage(PlayerSlot p, TransitionPoint gate)
	{
		if (!gate || !p.Hero)
		{
			return false;
		}
		Collider2D component = gate.GetComponent<Collider2D>();
		Collider2D component2 = p.Hero.GetComponent<Collider2D>();
		if (!component || !component2)
		{
			return false;
		}
		Bounds bounds = component.bounds;
		Bounds bounds2 = component2.bounds;
		return LandingSpace.Overlaps(bounds.center.x, bounds.center.y, bounds.size.x, bounds.size.y, bounds2.center.x, bounds2.center.y, bounds2.size.x, bounds2.size.y);
	}

	internal virtual bool SafeToRelease(PlayerSlot p, Vector3 point)
	{
		return s.Landing.Clear(point, p, shareFloor: true, 0f, standingContact: true);
	}

	internal virtual bool EntrySpace(PlayerSlot player, RoomEntryPose pose, int direction, out Vector3 point)
	{
		point = pose.Position;
		if (direction == 0)
		{
			return false;
		}
		if (SafeToRelease(player, point))
		{
			return true;
		}
		for (int i = 1; i <= 6; i++)
		{
			Vector3 vector = pose.Position + Vector3.right * ((float)(direction * i) * 0.25f);
			if (SafeToRelease(player, vector))
			{
				point = vector;
				return true;
			}
		}
		return false;
	}

	internal virtual void Align(PlayerSlot p, RoomEntryPose pose, Vector3 point, bool animate)
	{
		HeroController hero = p.Hero;
		point.z = hero.transform.position.z;
		hero.transform.position = point;
		hero.cState.onGround = pose.Grounded;
		hero.cState.falling = !pose.Grounded && pose.Velocity.y <= 0f;
		bool flag = hero.cState.facingRight != pose.FacingRight;
		if (!flag && !animate)
		{
			return;
		}
		using (s.Context.Enter(p))
		{
			if (flag)
			{
				if (pose.FacingRight)
				{
					hero.FaceRight();
				}
				else
				{
					hero.FaceLeft();
				}
			}
			if (animate)
			{
				SetState(hero, pose.Grounded ? ActorStates.idle : ActorStates.airborne);
				Animation.Get(hero).PlayClip(pose.Grounded ? "Idle" : "Airborne");
			}
		}
	}

	internal virtual void Release(PlayerSlot p, RoomEntryPose pose, Vector3 point, TransitionPoint gate)
	{
		using (s.Context.Enter(p))
		{
			HeroController hero = p.Hero;
			bool flag = pose.Grounded && s.Landing.Standing(point, p);
			hero.cState.onGround = flag;
			hero.cState.falling = !flag && pose.Velocity.y <= 0f;
			SetState(hero, flag ? ActorStates.idle : ActorStates.airborne);
			hero.AffectedByGravity(gravityApplies: true);
			hero.Body.simulated = true;
			hero.Body.linearVelocity = pose.Velocity;
			s.IgnorePartyCollisions(p);
			if (flag && pose.Sprinting)
			{
				NativeLocomotion.ResumeEntranceSprint(hero);
			}
			if (flag)
			{
				p.SafePoint = hero.transform.position;
				p.HasSafePoint = true;
				hero.SetHazardRespawn(p.SafePoint, pose.FacingRight);
			}
			else if (!gate.nonHazardGate && (bool)gate.respawnMarker && gate.respawnMarker.gameObject.scene == SceneManager.GetActiveScene())
			{
				p.Data.SetHazardRespawn(gate.respawnMarker);
			}
		}
	}
}
