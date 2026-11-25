using System;
using System.Reflection;
using GlobalEnums;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal class TransitionBackend
{
	private sealed class NativeWait : TransitionWaitLease
	{
		private readonly LocalSession s;

		private readonly PlayerSlot p;

		private readonly HeroController hero;

		private readonly Rigidbody2D body;

		private readonly ActorVeil veil;

		private readonly Vector2 velocity;

		private readonly bool simulated;

		internal NativeWait(LocalSession s, PlayerSlot p)
		{
			this.s = s;
			this.p = p;
			hero = p.Hero;
			body = hero.Body;
			velocity = body.linearVelocity;
			simulated = body.simulated;
			veil = new ActorVeil(hero.gameObject);
		}

		internal override void Hold()
		{
			if ((bool)hero && (bool)body)
			{
				body.linearVelocity = Vector2.zero;
				s.SetSimulation(p, value: false);
				veil.Hide();
			}
		}

		internal override void Restore()
		{
			try
			{
				veil.Restore();
			}
			finally
			{
				if ((bool)hero && (bool)body && (object)p.Hero == hero && (object)hero.Body == body)
				{
					s.SetSimulation(p, simulated);
					body.linearVelocity = velocity;
				}
			}
		}
	}

	protected readonly LocalSession Session;

	private static readonly FieldAccess.InstanceField<TransitionPoint, bool> Activated = FieldAccess.Instance<TransitionPoint, bool>("activated");

	private static readonly Action<TransitionPoint, Collider2D> NativeGate = (Action<TransitionPoint, Collider2D>)Delegate.CreateDelegate(typeof(Action<TransitionPoint, Collider2D>), typeof(TransitionPoint).GetMethod("TryDoTransition", BindingFlags.Instance | BindingFlags.NonPublic));

	internal virtual int GroupSize => Session.Count;

	internal virtual bool RoomReady => Session.RoomReady;

	internal virtual bool GameplayAllowed => Session.GameplayAllowed;

	internal virtual bool LoadingBlock => TransitionPoint.IsTransitionBlocked;

	internal virtual bool RegroupAllowed
	{
		get
		{
			PlayerSlot[] slots = Session.Slots;
			foreach (PlayerSlot p in slots)
			{
				if (!Session.IsCurrent(p))
				{
					continue;
				}
				SilkRescue rescue = Session.Rescue;
				if (rescue == null || !rescue.IsGhost(p) || Session.Rescue.TravelReady(p))
				{
					PartyRecovery recovery = Session.Recovery;
					if (recovery == null || !recovery.Active(p) || Session.Recovery.TravelReady(p))
					{
						continue;
					}
				}
				return false;
			}
			return true;
		}
	}

	internal virtual bool RecoverableInventory
	{
		get
		{
			PartyInventory inventory = Session.Inventory;
			if (inventory != null && inventory.CanRecoverForExit && !Session.PanelOpen && !Session.Manager.isPaused)
			{
				return Application.isFocused;
			}
			return false;
		}
	}

	internal TransitionBackend(LocalSession session)
	{
		Session = session;
	}

	internal virtual bool DoorAvailable(TransitionPoint gate)
	{
		if (!gate.IsDisabled)
		{
			return !gate.IsBlocked;
		}
		return false;
	}

	internal virtual bool InspectedDoorAvailable(TransitionPoint gate)
	{
		return !gate.IsBlocked;
	}

	internal virtual bool DoorContact(TransitionPoint gate, PlayerSlot p)
	{
		return Session.Interactions.Contains(gate, p);
	}

	internal virtual bool ContactAlive(Collider2D collider)
	{
		return collider;
	}

	internal virtual PlayerSlot? ContactOwner(Collider2D collider)
	{
		return Session.Resolve(collider);
	}

	internal virtual bool RetiredContact(Collider2D collider)
	{
		return Session.RetiredSource(collider.gameObject);
	}

	internal virtual bool CanExit(PlayerSlot p, TransitionPoint gate, Collider2D collider)
	{
		return PartyTransitions.NativeCanExit(p, gate, collider);
	}

	internal virtual void PushInside(PlayerSlot p, TransitionPoint gate, Collider2D collider)
	{
		PartyTransitions.PushInside(p, gate, collider);
	}

	internal virtual bool Active(TransitionPoint gate)
	{
		if ((bool)gate)
		{
			return Activated.Get(gate);
		}
		return false;
	}

	internal virtual bool Valid(TransitionPoint gate)
	{
		if ((bool)gate && gate.isActiveAndEnabled && !gate.isInactive && !Activated.Get(gate) && !string.IsNullOrEmpty(gate.targetScene))
		{
			return !string.IsNullOrEmpty(gate.entryPoint);
		}
		return false;
	}

	internal virtual bool Available(PlayerSlot p)
	{
		if (p.Requested && p.Error.Length == 0 && p.Alive && p.Connected && !p.Suspended)
		{
			PartyTransports transports = Session.Transports;
			if ((transports == null || !transports.Has(p)) && !Session.Rescue.IsGhost(p) && !p.Hero.cState.transitioning && !p.Hero.cState.hazardDeath && !p.Hero.cState.isInCutsceneMovement && (!p.Hero.controlReqlinquished || NativeLocomotion.Tracking(Session, p)))
			{
				return !p.Data.atBench;
			}
		}
		return false;
	}

	internal virtual bool Regrouping(PlayerSlot p)
	{
		if (p.Requested && p.Ready && Session.IsCurrent(p) && p.Connected && !p.Suspended && p.Error.Length == 0)
		{
			SilkRescue rescue = Session.Rescue;
			if (rescue == null || !rescue.TravelReady(p))
			{
				return Session.Recovery?.TravelReady(p) ?? false;
			}
			return true;
		}
		return false;
	}

	internal virtual void RecoverExitAdmission()
	{
		Session.Inventory?.RecoverForExit();
		PartyInventory inventory = Session.Inventory;
		if (inventory == null || !inventory.Active)
		{
			PartySequences sequences = Session.Sequences;
			if (sequences == null || !sequences.BlocksExitBeyondRest)
			{
				Session.Benches.PrepareExit();
			}
		}
	}

	internal virtual void PrepareTravel()
	{
		PlayerSlot[] slots = Session.Slots;
		foreach (PlayerSlot p in slots)
		{
			if (Session.IsCurrent(p))
			{
				Session.Rescue?.Cancel(p, returnToSafety: false);
				Session.Recovery?.LeavingScene(p);
			}
		}
		Session.Camera?.Reset();
	}

	internal virtual TransitionWaitLease Capture(PlayerSlot p)
	{
		return new NativeWait(Session, p);
	}

	internal virtual void Dispatch(TransitionPoint gate, PlayerSlot p)
	{
		if (gate.isADoor)
		{
			gate.Interact();
			return;
		}
		Collider2D component = p.Hero.GetComponent<Collider2D>();
		if (!component)
		{
			throw new InvalidOperationException("El jugador que inició la salida no tiene collider.");
		}
		NativeGate(gate, component);
	}

	internal virtual void ReturnFromExit(TransitionPoint gate, PlayerSlot player)
	{
		if (!gate || gate.isADoor || !RoomReady)
		{
			return;
		}
		HeroController hero = player.Hero;
		Rigidbody2D body = hero.Body;
		Collider2D component = gate.GetComponent<Collider2D>();
		if (!body || !body.simulated || !component || !component.enabled)
		{
			return;
		}
		Vector3 position = hero.transform.position;
		Session.Landing.Shape(player, out var size, out var offset);
		GatePosition gatePosition = gate.GetGatePosition();
		if (!TryRetreat(position, (Vector2)position + offset, size * 0.5f, component.bounds, gatePosition, out var inside))
		{
			return;
		}
		bool flag = gatePosition != GatePosition.bottom && Session.Landing.Clear(inside, player, shareFloor: true, 0f, standingContact: true);
		if (!flag)
		{
			PersonalCheckpoints checkpoints = Session.Checkpoints;
			if (checkpoints != null && checkpoints.TrySupported(player, out var point))
			{
				inside = point;
				flag = true;
			}
		}
		if (flag)
		{
			body.linearVelocity = Vector2.zero;
			body.position = inside;
			hero.transform.position = inside;
		}
	}

	internal static bool TryRetreat(Vector3 position, Vector2 center, Vector2 radius, Bounds zone, GatePosition side, out Vector3 inside)
	{
		inside = position;
		bool flag = ((side == GatePosition.top || side == GatePosition.bottom) ? true : false);
		bool flag2 = flag;
		flag = !flag2;
		if (flag)
		{
			bool flag3 = (uint)(side - 1) <= 1u;
			flag = !flag3;
		}
		if (flag)
		{
			return false;
		}
		flag = (uint)side <= 1u;
		float num = (flag ? 1 : (-1));
		float num2 = (flag2 ? center.x : center.y);
		float num3 = (flag2 ? zone.center.x : zone.center.y);
		float num4 = (flag2 ? (zone.extents.x + radius.x) : (zone.extents.y + radius.y));
		float num5 = num * (flag2 ? zone.center.y : zone.center.x) - (flag2 ? zone.extents.y : zone.extents.x);
		float num6 = num * (flag2 ? center.y : center.x) + (flag2 ? radius.y : radius.x);
		float num7 = (flag2 ? (zone.size.y + 2f * radius.y) : (zone.size.x + 2f * radius.x));
		float num8 = num6 - num5;
		if (!PartyMath.Finite(num8) || !PartyMath.Finite(num4) || !PartyMath.Finite(num7) || !(Mathf.Abs(num2 - num3) <= num4) || num8 < -0.05f || num8 > num7 + 2f)
		{
			return false;
		}
		float num9 = (0f - num) * (num8 + 0.18f);
		if (flag2)
		{
			inside.y += num9;
		}
		else
		{
			inside.x += num9;
		}
		return true;
	}
}
