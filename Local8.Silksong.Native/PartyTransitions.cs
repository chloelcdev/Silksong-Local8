using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using GlobalEnums;
using Local8.Silksong.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Local8.Silksong.Native;

internal sealed class PartyTransitions
{
	private struct Crossing
	{
		internal ActorPreparation Identity;

		internal Collider2D Collider;

		internal Vector2 Center;

		internal Vector2 Velocity;

		internal double Time;

		internal double FixedTime;

		internal int Scene;
	}

	private sealed class Inspection
	{
		internal readonly PlayerSlot Player;

		internal readonly ActorPreparation Identity;

		internal readonly object Token;

		internal readonly TransitionPoint Gate;

		internal readonly int Version;

		internal readonly bool Owned;

		internal bool Consumed;

		internal Inspection(LocalSession s, PlayerSlot p, object token, TransitionPoint gate, int version, bool owned)
		{
			Player = p;
			Identity = new ActorPreparation(s, p);
			Token = token;
			Gate = gate;
			Version = version;
			Owned = owned;
		}
	}

	private sealed class Request
	{
		internal PlayerSlot Player;

		internal ActorHandle Handle;

		internal ActorPreparation Identity;

		internal TransitionPoint Gate;

		internal string Destination = "";

		internal TransitionWaitLease Body;
	}

	private readonly Crossing[] crossings = new Crossing[8];

	private static readonly FieldAccess.InstanceField<TransitionPoint, Collider2D?> GateCollider = FieldAccess.Instance<TransitionPoint, Collider2D>("collider");

	private readonly ConditionalWeakTable<InspectDoor, Inspection> inspections = new ConditionalWeakTable<InspectDoor, Inspection>();

	private static readonly FieldAccess.InstanceField<InspectDoor, InteractableBase> InspectedTarget = FieldAccess.Instance<InspectDoor, InteractableBase>("door");

	private static readonly FieldAccess.InstanceField<InteractableBase, bool> InspectionCheck = FieldAccess.Instance<InteractableBase, bool>("checkControlVersion");

	private static readonly FieldAccess.InstanceField<InteractableBase, int> InspectionVersion = FieldAccess.Instance<InteractableBase, int>("expectedControlVersion");

	private readonly LocalSession s;

	private readonly ExitBallot ballot;

	private readonly Request?[] requests = new Request[8];

	private TransitionPoint? starting;

	private Request? committing;

	private int clearing;

	private readonly TransitionBackend backend;

	private readonly TransitionControlBackend controls;

	internal readonly TransitionLifetimes Lifetimes;

	private const float BlockedWaitLimit = 18f;

	private string lastError = "";

	private string reportedPhase = "";

	private float diagnosticElapsed;

	private float blockedElapsed;

	private float retryDelay;

	private float noticeRemaining;

	internal bool WaitBlocked { get; private set; }

	internal bool ShowExitRetry => noticeRemaining > 0f;

	internal bool Pending => ballot.Count > 0;

	internal int Waiting => ballot.Count;

	internal int Seconds => (int)Math.Ceiling(ballot.Remaining);

	internal float Progress => (float)ballot.Progress;

	// True while bodies are held hidden for a committed party exit (until the old scene unloads).
	internal bool HoldingBodies => held.Count > 0;

	internal bool Starting
	{
		get
		{
			if ((object)starting != null)
			{
				return backend.Active(starting);
			}
			return false;
		}
	}

	private void ScanCrossings()
	{
		if (backend.GroupSize >= 2 && !Starting && backend.GameplayAllowed)
		{
			PartySequences sequences = s.Sequences;
			if (sequences == null || !sequences.BlocksExit)
			{
				double timeAsDouble = Time.timeAsDouble;
				double fixedTimeAsDouble = Time.fixedTimeAsDouble;
				int handle = SceneManager.GetActiveScene().handle;
				PlayerSlot[] slots = s.Slots;
				foreach (PlayerSlot playerSlot in slots)
				{
					Crossing crossing = crossings[playerSlot.Index];
					crossings[playerSlot.Index] = default;
					if (!Eligible(playerSlot) || playerSlot.WaitingForExit || !playerSlot.Hero.isHeroInPosition || !playerSlot.Hero.Body.simulated)
					{
						continue;
					}
					BoxCollider2D component = playerSlot.Hero.GetComponent<BoxCollider2D>();
					if (!component || !component.isActiveAndEnabled || component.gameObject.layer != 9)
					{
						continue;
					}
					Bounds bounds = component.bounds;
					Vector2 vector = bounds.center;
					Vector2 linearVelocity = playerSlot.Hero.Body.linearVelocity;
					crossings[playerSlot.Index] = new Crossing
					{
						Identity = new ActorPreparation(s, playerSlot),
						Collider = component,
						Center = vector,
						Velocity = linearVelocity,
						Time = timeAsDouble,
						FixedTime = fixedTimeAsDouble,
						Scene = handle
					};
					if (!crossing.Identity.Current || crossing.Scene != handle || (object)crossing.Collider != component || !PlausibleExitMotion(timeAsDouble - crossing.Time, fixedTimeAsDouble - crossing.FixedTime, Vector2.Distance(vector, crossing.Center), Math.Max(linearVelocity.magnitude, crossing.Velocity.magnitude)))
					{
						continue;
					}
					TransitionPoint transitionPoint = null;
					float num = 1f;
					foreach (TransitionPoint transitionPoint2 in TransitionPoint.TransitionPoints)
					{
						if (!transitionPoint2 || transitionPoint2.isADoor || transitionPoint2.gameObject.scene.handle != handle || !ValidGate(transitionPoint2))
						{
							continue;
						}
						PartyRoomArrival arrival = s.Arrival;
						if ((arrival == null || !arrival.BlocksContact(playerSlot, transitionPoint2)) && GateCollider.Get(transitionPoint2) is BoxCollider2D boxCollider2D && (bool)boxCollider2D && boxCollider2D.isActiveAndEnabled && boxCollider2D.isTrigger)
						{
							Matrix4x4 localToWorldMatrix = boxCollider2D.transform.localToWorldMatrix;
							if (!(Mathf.Abs(localToWorldMatrix.m01) > 0.0001f) && !(Mathf.Abs(localToWorldMatrix.m10) > 0.0001f) && ExitCrossing(crossing.Center, vector, bounds.extents, boxCollider2D.bounds, transitionPoint2.GetGatePosition(), out var entry) && !(entry >= num) && backend.CanExit(playerSlot, transitionPoint2, component))
							{
								num = entry;
								transitionPoint = transitionPoint2;
							}
						}
					}
					if (!transitionPoint || !crossing.Identity.Current)
					{
						continue;
					}
					LocalSession localSession = s;
					string[] array = new string[8] { "swept contact ", transitionPoint.targetScene, "/", transitionPoint.entryPoint, " from=", null, null, null };
					Vector2 center = crossing.Center;
					array[5] = center.ToString();
					array[6] = " to=";
					center = vector;
					array[7] = center.ToString();
					localSession.ReportFlow("exit", string.Concat(array), playerSlot.Index + 1);
					try
					{
						if (Gate(transitionPoint, component))
						{
							backend.Dispatch(transitionPoint, playerSlot);
						}
					}
					catch (Exception ex)
					{
						lastError = ex.ToString();
						s.ReportFlow("exit", "swept contact failed: " + lastError, playerSlot.Index + 1);
						s.Status = "No se pudo iniciar la salida detectada al cruzar. Puedes volver a intentarlo.";
						break;
					}
					if (!s.RoomReady || Starting)
					{
						break;
					}
				}
				return;
			}
		}
		Array.Clear(crossings, 0, crossings.Length);
	}

	internal static bool PlausibleExitMotion(double elapsed, double physicsElapsed, double distance, double speed)
	{
		if (!PartyMath.Finite(elapsed) || !PartyMath.Finite(physicsElapsed) || !PartyMath.Finite(distance) || !PartyMath.Finite(speed) || elapsed <= 0.0 || elapsed > 0.2 || physicsElapsed < 0.0 || physicsElapsed > 0.2 || distance < 0.05 || speed < 0.0)
		{
			return false;
		}
		return distance <= speed * Math.Max(elapsed, physicsElapsed) + 0.4;
	}

	internal static bool ExitCrossing(Vector2 from, Vector2 to, Vector2 radius, Bounds gate, GatePosition side, out float entry)
	{
		entry = 0f;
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
		if (!PartyMath.Finite(radius.x) || !PartyMath.Finite(radius.y) || radius.x <= 0f || radius.y <= 0f)
		{
			return false;
		}
		flag = (uint)side <= 1u;
		float num = (flag ? 1 : (-1));
		float num2 = num * (flag2 ? from.y : from.x);
		float num3 = num * (flag2 ? to.y : to.x);
		float num4 = num * (flag2 ? gate.center.y : gate.center.x);
		float num5 = (flag2 ? gate.extents.y : gate.extents.x);
		float num6 = (flag2 ? gate.extents.x : gate.extents.y);
		float num7 = (flag2 ? gate.center.x : gate.center.y);
		float num8 = (flag2 ? from.x : from.y);
		float num9 = (flag2 ? to.x : to.y);
		float num10 = (flag2 ? radius.y : radius.x);
		float num11 = (flag2 ? radius.x : radius.y);
		if (!PartyMath.Finite(num2) || !PartyMath.Finite(num3) || !PartyMath.Finite(num4) || !PartyMath.Finite(num5) || !PartyMath.Finite(num6) || !PartyMath.Finite(num7) || !PartyMath.Finite(num8) || !PartyMath.Finite(num9) || num5 <= 0f || num6 <= 0f || num2 - num10 >= num4 + num5 || num3 - num10 < num4 + num5 || num3 <= num2)
		{
			return false;
		}
		entry = Mathf.Max(0f, (num4 - num5 - num10 - num2) / (num3 - num2));
		float num12 = num8 + (num9 - num8) * Mathf.Clamp01((num4 - num2) / (num3 - num2));
		float num13 = num8 + (num9 - num8) * entry;
		if (Mathf.Abs(num12 - num7) < num6 + num11)
		{
			return Mathf.Abs(num13 - num7) < num6 + num11;
		}
		return false;
	}

	internal void DisableInspection(InspectDoor source)
	{
		PlayerSlot playerSlot = s.Context.Current ?? s.Primary;
		object obj = s.InteractionRouting.Token(source);
		TransitionPoint transitionPoint = InspectedTarget.Get(source) as TransitionPoint;
		bool num = backend.GroupSize > 1 && !s.Context.IsTargetSelection && obj != null && s.InteractionRouting.BoundFor(source) == playerSlot && s.IsCurrent(playerSlot) && (object)transitionPoint != null && transitionPoint.isADoor && s.InteractionRouting.CurrentActivation(source, obj, playerSlot);
		int controlVersion = HeroController.ControlVersion;
		bool flag = !playerSlot.Hero.controlReqlinquished && !controls.Locked(playerSlot.Hero);
		ActorPreparation actorPreparation = new ActorPreparation(s, playerSlot);
		controls.Disable(source);
		if (num && actorPreparation.Current && (object)InspectedTarget.Get(source) == transitionPoint && s.InteractionRouting.Token(source) == obj)
		{
			int controlVersion2 = HeroController.ControlVersion;
			inspections.Remove(source);
			inspections.Add(source, new Inspection(s, playerSlot, obj, transitionPoint, controlVersion2, flag && playerSlot.Hero.controlReqlinquished && controlVersion2 == controlVersion + 1 && (object)controls.Blocker() == source));
			if (flag && playerSlot.Hero.controlReqlinquished && controlVersion2 == controlVersion + 1 && (object)controls.Blocker() == source)
			{
				InspectionCheck.Set(source, value: true);
				InspectionVersion.Set(source, controlVersion2);
			}
			s.Trace?.Record("interaction", "door-inspect take target=" + transitionPoint.targetScene + " entry=" + transitionPoint.entryPoint + " control=" + controlVersion2 + " request=" + s.InteractionRouting.Version, playerSlot.Index + 1);
		}
	}

	internal void InspectedDoor(InspectDoor source, InteractableBase target)
	{
		if (!inspections.TryGetValue(source, out Inspection value))
		{
			if (backend.GroupSize >= 2 && target is TransitionPoint { isADoor: not false })
			{
				s.Trace?.Record("interaction", "door-inspect rejected missing request take");
			}
			else
			{
				target.Interact();
			}
			return;
		}
		PlayerSlot player = value.Player;
		if (value.Consumed || !value.Identity.Current || s.Context.IsTargetSelection || s.Context.Current != player || !s.InteractionRouting.CurrentActivation(source, value.Token, player) || s.InteractionRouting.BoundFor(source) != player)
		{
			s.Trace?.Record("interaction", "door-inspect rejected stale/foreign edge", player.Index + 1);
			return;
		}
		value.Consumed = true;
		if (!value.Owned || HeroController.ControlVersion != value.Version || (object)controls.Blocker() != source || controls.Locked(player.Hero) || player.Hero.cState.isInCutsceneMovement || player.Hero.cState.transitioning || player.Hero.cState.hazardDeath || player.Data.atBench)
		{
			s.Trace?.Record("interaction", "door-inspect rejected changed control take captured=" + value.Version + " current=" + HeroController.ControlVersion, player.Index + 1);
			return;
		}
		InspectionCheck.Set(source, value: true);
		InspectionVersion.Set(source, value.Version);
		controls.Enable(source);
		if (value.Identity.Current && s.InteractionRouting.Token(source) == value.Token && (object)InspectedTarget.Get(source) == value.Gate && (object)target == value.Gate && HeroController.ControlVersion == value.Version && !player.Hero.controlReqlinquished && backend.RoomReady && backend.GameplayAllowed && ValidGate(value.Gate) && backend.InspectedDoorAvailable(value.Gate) && Eligible(player))
		{
			s.InteractionRouting.Complete(source);
			s.Trace?.Record("interaction", "door-inspect handoff target=" + value.Gate.targetScene + " entry=" + value.Gate.entryPoint + " waiters=" + Waiting + " remaining=" + Seconds, player.Index + 1);
			if (AdmitDoor(value.Gate, player, inspected: true))
			{
				backend.Dispatch(value.Gate, player);
			}
		}
	}

	internal PartyTransitions(LocalSession session, TransitionBackend? backend = null, TransitionControlBackend? controls = null)
	{
		s = session;
		ballot = new ExitBallot(s.Registry);
		this.backend = backend ?? new TransitionBackend(session);
		this.controls = controls ?? new TransitionControlBackend();
		Lifetimes = new TransitionLifetimes(session, this.controls);
	}

	private static string Destination(TransitionPoint gate)
	{
		return gate.targetScene + "\0" + gate.entryPoint;
	}

	private bool Eligible(PlayerSlot p)
	{
		if (s.IsCurrent(p))
		{
			if (!backend.Available(p))
			{
				return SharedWeakness.ExitParticipant(s, p);
			}
			return true;
		}
		return false;
	}

	private bool ValidGate(TransitionPoint gate)
	{
		if (!backend.LoadingBlock)
		{
			return backend.Valid(gate);
		}
		return false;
	}

	private bool Committing(TransitionPoint gate, PlayerSlot p)
	{
		Request request = committing;
		if (request != null && (object)request.Gate == gate && request.Player == p && request.Identity.Current && request.Handle == p.Handle)
		{
			return !s.Context.IsTargetSelection;
		}
		return false;
	}

	internal static bool NativeCanExit(PlayerSlot p, TransitionPoint gate, Collider2D collider)
	{
		HeroControllerStates cState = p.Hero.cState;
		return CanExit(cState, gate.GetGatePosition(), collider.transform.localScale.x < 0f, cState.isBinding && p.Hero.IsShamanCrestEquipped());
	}

	internal static bool CanExit(HeroControllerStates state, GatePosition side, bool flipped, bool shaman)
	{
		if (state.recoiling || state.isInCutsceneMovement)
		{
			return false;
		}
		if (state.isBinding)
		{
			return shaman;
		}
		if ((state.superDashing || state.superDashOnWall) && side != GatePosition.top)
		{
			return false;
		}
		if (side == GatePosition.right && ((!flipped && !state.isBackSprinting) || (flipped && state.isBackSprinting)))
		{
			return false;
		}
		if (side == GatePosition.left && ((flipped && !state.isBackSprinting) || (!flipped && state.isBackSprinting)))
		{
			return false;
		}
		return true;
	}

	internal bool Gate(TransitionPoint gate, Collider2D collider)
	{
		if (!backend.ContactAlive(collider))
		{
			return false;
		}
		PlayerSlot playerSlot = backend.ContactOwner(collider);
		if (playerSlot == null)
		{
			return !backend.RetiredContact(collider);
		}
		PartyRoomArrival arrival = s.Arrival;
		if (arrival != null && arrival.BlocksContact(playerSlot, gate))
		{
			return false;
		}
		if (committing != null)
		{
			return Committing(gate, playerSlot);
		}
		if (Starting || playerSlot.WaitingForExit)
		{
			return false;
		}
		if (gate.isADoor)
		{
			if (playerSlot.Index == 0)
			{
				PartySequences sequences = s.Sequences;
				if (sequences == null)
				{
					return true;
				}
				return !sequences.BlocksExit;
			}
			return false;
		}
		if (!backend.RoomReady || backend.GroupSize < 2 || (!backend.GameplayAllowed && !backend.RecoverableInventory) || !ValidGate(gate) || !Eligible(playerSlot))
		{
			if (playerSlot.Index == 0)
			{
				PartySequences sequences2 = s.Sequences;
				if (sequences2 == null)
				{
					return true;
				}
				return !sequences2.BlocksExit;
			}
			return false;
		}
		if (!backend.CanExit(playerSlot, gate, collider))
		{
			if (playerSlot.Index != 0)
			{
				backend.PushInside(playerSlot, gate, collider);
			}
			return playerSlot.Index == 0;
		}
		if (!s.Settings.WaitForParty.Value && playerSlot.Index == 0)
		{
			PartySequences sequences3 = s.Sequences;
			if ((sequences3 == null || !sequences3.BlocksExit) && !backend.RecoverableInventory)
			{
				return true;
			}
		}
		if (retryDelay > 0f)
		{
			backend.ReturnFromExit(gate, playerSlot);
			return false;
		}
		Add(playerSlot, gate);
		return false;
	}

	internal static void PushInside(PlayerSlot p, TransitionPoint gate, Collider2D collider)
	{
		Collider2D component = gate.GetComponent<Collider2D>();
		if ((bool)component)
		{
			Bounds bounds = component.bounds;
			Bounds bounds2 = collider.bounds;
			Vector3 vector = default;
			GatePosition gatePosition = gate.GetGatePosition();
			switch (gatePosition)
			{
			case GatePosition.right:
				vector.x = bounds.min.x - bounds2.max.x;
				break;
			case GatePosition.left:
				vector.x = bounds.max.x - bounds2.min.x;
				break;
			case GatePosition.top:
				vector.y = bounds.min.y - bounds2.max.y;
				break;
			case GatePosition.bottom:
				vector.y = bounds.max.y - bounds2.min.y;
				break;
			}
			Vector2 linearVelocity = p.Hero.Body.linearVelocity;
			switch (gatePosition)
			{
			case GatePosition.right:
			case GatePosition.left:
				linearVelocity.x = 0f;
				break;
			case GatePosition.top:
			case GatePosition.bottom:
				linearVelocity.y = 0f;
				break;
			}
			p.Hero.Body.linearVelocity = linearVelocity;
			p.Hero.transform.position += vector;
		}
	}

	internal SharedWeakness.Run? WeakHandoff(TransitionPoint gate, PlayerSlot p)
	{
		if (!Committing(gate, p))
		{
			return SharedWeakness.Authored(s, p);
		}
		return SharedWeakness.TravelStamp(s);
	}

	internal bool Door(TransitionPoint gate, PlayerSlot p)
	{
		return AdmitDoor(gate, p, inspected: false);
	}

	private bool AdmitDoor(TransitionPoint gate, PlayerSlot p, bool inspected)
	{
		if (committing != null)
		{
			return Committing(gate, p);
		}
		if (Starting || p.WaitingForExit)
		{
			return false;
		}
		PartySequences sequences = s.Sequences;
		if (sequences != null && sequences.NativeStoryDoor(p))
		{
			return true;
		}
		if (!backend.RoomReady || backend.GroupSize < 2 || (!backend.GameplayAllowed && !backend.RecoverableInventory) || !ValidGate(gate) || !Eligible(p) || !(inspected ? backend.InspectedDoorAvailable(gate) : backend.DoorAvailable(gate)))
		{
			if (p.Index == 0)
			{
				PartySequences sequences2 = s.Sequences;
				if (sequences2 == null)
				{
					return true;
				}
				return !sequences2.BlocksExit;
			}
			return false;
		}
		if (!inspected && !backend.DoorContact(gate, p))
		{
			return p.Index == 0;
		}
		if (!s.Settings.WaitForParty.Value && p.Index == 0)
		{
			PartySequences sequences3 = s.Sequences;
			if ((sequences3 == null || !sequences3.BlocksExit) && !backend.RecoverableInventory)
			{
				return true;
			}
		}
		Add(p, gate);
		return false;
	}

	private void Add(PlayerSlot p, TransitionPoint gate)
	{
		if (clearing > 0 || committing != null || retryDelay > 0f || SharedWeakness.Active(s) || s.Context.IsTargetSelection || !Eligible(p) || !ValidGate(gate))
		{
			return;
		}
		Request request = new Request
		{
			Player = p,
			Handle = p.Handle,
			Identity = new ActorPreparation(s, p),
			Gate = gate,
			Destination = Destination(gate),
			Body = backend.Capture(p)
		};
		if (!request.Identity.Current)
		{
			return;
		}
		int num = 0;
		if (!Pending)
		{
			blockedElapsed = (diagnosticElapsed = (noticeRemaining = 0f));
			WaitBlocked = false;
			reportedPhase = "";
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot p2 in slots)
			{
				if (Eligible(p2) || backend.Regrouping(p2))
				{
					num++;
				}
			}
		}
		float num2 = s.Settings.ExitWait.Value;
		float num3 = s.Settings.ExitExtraWait.Value;
		if (!PartyMath.Finite(num2))
		{
			num2 = 5f;
		}
		if (!PartyMath.Finite(num3))
		{
			num3 = 1f;
		}
		double wait = (s.Settings.WaitForParty.Value ? (num2 + (float)Math.Max(0, num - 1) * num3) : 0f);
		if (!ballot.Add(p.Handle, request.Destination, wait))
		{
			return;
		}
		requests[p.Index] = request;
		try
		{
			p.WaitingForExit = true;
			p.Actions.ClearInputState();
			Array.Clear(p.Queue, 0, p.Queue.Length);
			request.Body.Hold();
			s.Trace?.Record("interaction", "exit-wait add scene=" + gate.targetScene + " entry=" + gate.entryPoint + " waiters=" + Waiting + " remaining=" + Seconds + " generation=" + p.Handle.Generation, p.Index + 1);
			lastError = "";
			s.Status = s.Settings.Name(p.Index) + " espera al grupo en la salida.";
		}
		catch
		{
			Cancel(p);
			throw;
		}
	}

	internal void Tick()
	{
		if (held.Count > 0 && !s.Manager.IsInSceneTransition && (starting == null || !backend.Active(starting)) && Time.unscaledTime - heldSince > 4f)
		{
			s.ReportFlow("exit", "WARNING hidden waiting bodies outlived their transition; restoring as a fallback");
			RestoreHeld(held, "fallback: no scene transition in progress");
		}
		if (!backend.RoomReady)
		{
			Array.Clear(crossings, 0, crossings.Length);
			return;
		}
		if (!Starting && s.GameplayAllowed)
		{
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				if (playerSlot.Index == 0 || !Eligible(playerSlot) || playerSlot.WaitingForExit || (!playerSlot.Actions.Up.WasPressed && !playerSlot.Actions.Down.WasPressed) || playerSlot.Actions.Left.IsPressed || playerSlot.Actions.Right.IsPressed)
				{
					continue;
				}
				TransitionPoint transitionPoint = s.Interactions.Door(playerSlot);
				if (!transitionPoint)
				{
					continue;
				}
				using (s.Context.Enter(playerSlot))
				{
					if (InteractManager.CanInteract && playerSlot.Hero.CanInteract())
					{
						Door(transitionPoint, playerSlot);
					}
				}
			}
		}
		ScanCrossings();
	}

	internal void TickWait(float delta, bool paused)
	{
		try
		{
			if ((object)starting != null && !backend.Active(starting))
			{
				starting = null;
			}
			if (!backend.RoomReady)
			{
				Array.Clear(crossings, 0, crossings.Length);
				if (Pending)
				{
					CancelAll("room unavailable");
				}
				return;
			}
			if (Pending && !paused && !backend.LoadingBlock)
			{
				if (!backend.RecoverableInventory)
				{
					PartySequences sequences = s.Sequences;
					if (sequences == null || !sequences.BlocksExit)
					{
						goto IL_00a5;
					}
				}
				backend.RecoverExitAdmission();
			}
			goto IL_00a5;
			IL_00a5:
			Advance(delta, backend.GameplayAllowed, paused);
		}
		catch (Exception ex)
		{
			try
			{
				CancelAll("exit update failed", retreat: true);
			}
			catch (Exception cleanup)
			{
				ex = RoutineErrors.Join("Exit update and cleanup failed.", ex, cleanup);
			}
			ExitFailed(ex.ToString());
		}
	}

	internal void Advance(float delta, bool advancing, bool paused = false)
	{
		if (s.Context.IsTargetSelection || clearing > 0 || committing != null)
		{
			return;
		}
		float num = ((!paused && PartyMath.Finite(delta) && delta > 0f) ? delta : 0f);
		retryDelay = Math.Max(0f, retryDelay - num);
		noticeRemaining = Math.Max(0f, noticeRemaining - num);
		if (!Pending)
		{
			return;
		}
		if (SharedWeakness.Active(s))
		{
			CancelAll("scripted weakness");
			return;
		}
		byte b = 0;
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			Request request = requests[playerSlot.Index];
			if (request != null)
			{
				if (!request.Identity.Current || request.Handle != playerSlot.Handle)
				{
					Cancel(playerSlot, "initiator replaced", retreat: false);
				}
				else if (!Eligible(playerSlot))
				{
					Cancel(playerSlot, "initiator unavailable", retreat: false);
				}
				else if (!backend.Valid(request.Gate))
				{
					Cancel(playerSlot, "gate disabled or already activated", retreat: true);
				}
				else if (request.Destination != Destination(request.Gate))
				{
					Cancel(playerSlot, "gate destination changed", retreat: true);
				}
			}
			if (Eligible(playerSlot) || backend.Regrouping(playerSlot))
			{
				b |= (byte)(1 << playerSlot.Index);
			}
		}
		if (!Pending)
		{
			return;
		}
		bool flag = s.Sequences?.BlocksExit ?? false;
		bool loadingBlock = backend.LoadingBlock;
		bool flag2 = (Eligible(s.Primary) || backend.Regrouping(s.Primary)) && backend.RegroupAllowed;
		bool flag3 = (advancing && !paused && !loadingBlock && !flag) & flag2;
		WaitBlocked = !flag3 && !paused;
		if (WaitBlocked)
		{
			blockedElapsed += num;
			ref string reference = ref lastError;
			string text;
			if (loadingBlock)
			{
				text = "native transition temporarily blocked";
			}
			else if (flag)
			{
				text = "native sequence owns travel";
			}
			else
			{
				text = ((!flag2) ? "party regroup unavailable" : "gameplay unavailable without pause");
			}
			reference = text;
			if (blockedElapsed >= 18f)
			{
				string text2 = lastError + " after " + blockedElapsed + "s";
				try
				{
					CancelAll("exit wait timed out: " + text2, retreat: true);
					return;
				}
				finally
				{
					ExitFailed(text2);
				}
			}
			if (flag)
			{
				s.Status = s.Sequences.ExitMessage;
			}
		}
		if (s.FlowDiagnosticsEnabled)
		{
			diagnosticElapsed += num;
			string text3;
			if (paused)
			{
				text3 = "paused";
			}
			else
			{
				text3 = (WaitBlocked ? lastError : "collecting");
			}
			if (text3 != reportedPhase || diagnosticElapsed >= 2f)
			{
				reportedPhase = text3;
				diagnosticElapsed = 0f;
				s.ReportFlow("exit", "phase=" + text3 + " remaining=" + Seconds + " votes=" + Waiting + " eligibleMask=" + b + " blockedSeconds=" + blockedElapsed);
			}
		}
		bool flag4 = ballot.Tick(b, num, flag3, out var winner, (double)s.Settings.ExitSpeedBonus.Value / 100.0);
		Request[] array = requests;
		foreach (Request request2 in array)
		{
			if (request2 != null && !ballot.Contains(request2.Handle))
			{
				Cancel(request2.Player, "vote expired", retreat: false);
			}
		}
		if (flag4)
		{
			Request request3 = requests[winner.Slot];
			if (request3 != null && request3.Handle == winner)
			{
				Commit(request3);
				return;
			}
			CancelAll("winning exit request missing", retreat: true);
			ExitFailed("winning exit request missing");
		}
	}

	internal void ExitFailed(string reason)
	{
		lastError = reason;
		retryDelay = 0.4f;
		noticeRemaining = 4f;
		s.Status = "Salida liberada. Puedes volver a intentarlo.";
		s.ReportFlow("exit", "safety-release " + reason);
	}

	private void Commit(Request winner)
	{
		PartySequences sequences = s.Sequences;
		if (sequences != null && sequences.BlocksExit)
		{
			return;
		}
		TransitionPoint gate = winner.Gate;
		PlayerSlot player = winner.Player;
		if (committing != null || clearing > 0 || requests[player.Index] != winner || !winner.Identity.Current || winner.Handle != player.Handle || !Eligible(player) || !ValidGate(gate) || winner.Destination != Destination(gate))
		{
			CancelAll("commit revalidation failed", retreat: true);
			ExitFailed("commit revalidation failed");
			return;
		}
		Request[] array = (Request[])requests.Clone();
		bool flag = false;
		TransitionLifetimes.Activation a = null;
		// Waiting players stay hidden until the old scene unloads (behind the fade). Restoring them here,
		// before the native transition even started, flashed P1 frozen at the bottom of the rope.
		List<KeyValuePair<PlayerSlot, TransitionWaitLease>> hold = new List<KeyValuePair<PlayerSlot, TransitionWaitLease>>();
		try
		{
			CancelAll("ballot resolved", retreat: false, hold);
			PartySequences sequences2 = s.Sequences;
			if (sequences2 != null && sequences2.BlocksExit)
			{
				s.Status = s.Sequences.ExitMessage;
				Reject(winner, "native sequence began during regroup");
				return;
			}
			if (!winner.Identity.Current || winner.Handle != player.Handle || !Eligible(player) || !ValidGate(gate) || winner.Destination != Destination(gate))
			{
				Reject(winner, "initiator or gate changed during regroup");
				return;
			}
			committing = winner;
			using (s.Context.Enter(player))
			{
				if (s.Context.IsTargetSelection || s.Context.Current != player)
				{
					return;
				}
				s.Trace?.Record("interaction", "exit-wait commit scene=" + gate.targetScene + " entry=" + gate.entryPoint + " generation=" + player.Handle.Generation, player.Index + 1);
				if (!backend.RegroupAllowed)
				{
					Reject(winner, "regroup unavailable");
					return;
				}
				backend.PrepareTravel();
				if (winner.Identity.Current && !(winner.Handle != player.Handle) && Eligible(player) && ValidGate(gate))
				{
					PartySequences sequences3 = s.Sequences;
					if (sequences3 == null || !sequences3.BlocksExit)
					{
						s.ReportFlow("exit", "commit destination=" + gate.targetScene + " entry=" + gate.entryPoint + " regroupStatesReleased=true", player.Index + 1);
						a = Lifetimes.Begin(gate, player, watch: true);
						backend.Dispatch(gate, player);
						flag = backend.Active(gate) || s.Manager.IsInSceneTransition;
						if (flag)
						{
							starting = gate;
						}
						else
						{
							Reject(winner, "native gate did not start");
						}
						return;
					}
				}
				Reject(winner, "initiator or gate changed during travel preparation");
			}
		}
		finally
		{
			if (flag || s.Manager.IsInSceneTransition)
			{
				HoldUntilUnload(hold);
			}
			else
			{
				RestoreHeld(hold, "transition did not start");
			}
			try
			{
				if (!flag && !s.Manager.IsInSceneTransition)
				{
					Lifetimes.AbortUnstarted(a);
					Request[] array2 = array;
					foreach (Request request in array2)
					{
						if (request != null && request.Identity.Current && Eligible(request.Player))
						{
							backend.ReturnFromExit(request.Gate, request.Player);
						}
					}
				}
			}
			finally
			{
				committing = null;
			}
		}
	}

	private readonly List<KeyValuePair<PlayerSlot, TransitionWaitLease>> held = new List<KeyValuePair<PlayerSlot, TransitionWaitLease>>();

	private float heldSince;

	private bool sceneHooks;

	private void HoldUntilUnload(List<KeyValuePair<PlayerSlot, TransitionWaitLease>> hold)
	{
		if (hold.Count != 0)
		{
			held.AddRange(hold);
			heldSince = Time.unscaledTime;
			// GameManager.UnloadingLevel subscriptions are re-routed by the mod's own hooks and did not
			// reach us (bodies arrived in Tut_02 hidden with physics off and were misplaced), so release on
			// Unity's scene events as well; the first one to fire wins.
			if (!sceneHooks)
			{
				sceneHooks = true;
				SceneManager.sceneUnloaded += OnSceneUnloaded;
				SceneManager.activeSceneChanged += OnActiveSceneChanged;
			}
			s.ReportFlow("exit", "keeping " + hold.Count + " waiting bodies hidden until the scene unloads");
		}
	}

	private void OnSceneUnloaded(Scene scene)
	{
		if (held.Count != 0)
		{
			ReleaseHeld("scene unloaded: " + scene.name);
		}
	}

	private void OnActiveSceneChanged(Scene from, Scene to)
	{
		if (held.Count != 0)
		{
			ReleaseHeld("active scene changed to " + to.name);
		}
	}

	private void RestoreHeld(List<KeyValuePair<PlayerSlot, TransitionWaitLease>> list, string reason)
	{
		if (list.Count == 0)
		{
			return;
		}
		int count = list.Count;
		foreach (KeyValuePair<PlayerSlot, TransitionWaitLease> item in list.ToArray())
		{
			try
			{
				item.Value.Restore();
			}
			catch (Exception ex)
			{
				s.ReportFlow("exit", "held body restore failed: " + ex.GetBaseException().Message, item.Key.Index + 1);
			}
		}
		list.Clear();
		s.ReportFlow("exit", "restored " + count + " hidden waiting bodies (" + reason + ")");
	}

	// Called from LocalSession.OnUnloadingLevel, before departures are captured.
	internal void ReleaseHeld(string reason)
	{
		RestoreHeld(held, reason);
	}

	private void Reject(Request request, string reason)
	{
		lastError = reason;
		noticeRemaining = 4f;
		s.Status = "Salida liberada. Puedes volver a intentarlo.";
		s.ReportFlow("exit", "dispatch-rejected destination=" + request.Destination.Replace('\0', '/') + " reason=" + reason, request.Player.Index + 1);
	}

	internal void Cancel(PlayerSlot p)
	{
		Cancel(p, "external cancellation", retreat: false);
	}

	internal void Withdraw(PlayerSlot p)
	{
		Cancel(p, "player left the exit", retreat: true);
	}

	internal void WithdrawParty()
	{
		CancelAll("party left the exit", retreat: true);
	}

	private void Cancel(PlayerSlot p, string reason, bool retreat, List<KeyValuePair<PlayerSlot, TransitionWaitLease>>? hold = null)
	{
		Request request = requests[p.Index];
		requests[p.Index] = null;
		p.WaitingForExit = false;
		if (request == null)
		{
			return;
		}
		ballot.Remove(request.Handle);
		s.ReportFlow("exit", "wait-released destination=" + request.Destination.Replace('\0', '/') + " generation=" + request.Handle.Generation + " reason=" + reason + " remaining=" + Seconds, p.Index + 1);
		if (request.Identity.Current || (s.Registry.TryGet(request.Handle, out HeroController actor) && (object)actor == p.Hero))
		{
			if (hold != null)
			{
				hold.Add(new KeyValuePair<PlayerSlot, TransitionWaitLease>(p, request.Body));
			}
			else
			{
				request.Body.Restore();
			}
		}
		if (request.Identity.Current)
		{
			p.Actions.ClearInputState();
			Array.Clear(p.Queue, 0, p.Queue.Length);
			p.ForceDreamRepress = true;
			if (retreat && Eligible(p))
			{
				backend.ReturnFromExit(request.Gate, p);
			}
		}
	}

	internal void CancelAll()
	{
		CancelAll("external cancellation");
	}

	internal void CancelAll(string reason, bool retreat = false, List<KeyValuePair<PlayerSlot, TransitionWaitLease>>? hold = null)
	{
		List<Exception> list = new List<Exception>();
		clearing++;
		try
		{
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot p in slots)
			{
				try
				{
					Cancel(p, reason, retreat, hold);
				}
				catch (Exception item)
				{
					list.Add(item);
				}
			}
		}
		finally
		{
			ballot.Clear();
			starting = null;
			blockedElapsed = (retryDelay = 0f);
			WaitBlocked = false;
			clearing--;
		}
		if (list.Count > 0)
		{
			throw new AggregateException("Party exit cleanup", list);
		}
	}

	internal object Snapshot()
	{
		return new
		{
			pending = Pending,
			waiting = Waiting,
			seconds = Seconds,
			starting = Starting,
			blocked = WaitBlocked,
			blockedSeconds = blockedElapsed,
			ballot = ballot.Snapshot(),
			error = lastError
		};
	}
}
