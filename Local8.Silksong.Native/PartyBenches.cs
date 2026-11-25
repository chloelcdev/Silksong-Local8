using System;
using System.Collections.Generic;
using GlobalEnums;
using HutongGames.PlayMaker;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyBenches
{
	private sealed class Group
	{
		internal RestBench Bench;

		internal InteractableBase Source;

		internal PlayerSlot Native;

		internal ActorPreparation Identity;

		internal Fsm Machine;

		internal object? Token;

		internal readonly BenchSeatLayout Layout = new BenchSeatLayout();

		internal Vector3 Origin;

		internal float Width;

		internal bool Started;

		internal bool Positioned;

		internal bool Held;

		internal bool NativeSnap;

		internal bool ExitRequested;
	}

	private sealed class Seat
	{
		internal Group Group;

		internal PlayerSlot Player;

		internal ActorPreparation Identity;

		internal int Number;

		internal int Control;

		internal int Animation;

		internal bool Armed;

		internal bool Simulated;

		internal bool PhysicsHeld;

		internal bool FloorAligned;

		internal Vector3 StandingPoint;

		internal Vector3 SeatedPoint;

		internal Rigidbody2D? Body;
	}

	private static readonly FieldAccess.InstanceField<HeroController, bool> Accepts = FieldAccess.Instance<HeroController, bool>("acceptingInput");

	private readonly List<Group> seatGroups = new List<Group>();

	private readonly Seat?[] seats = new Seat[8];

	private readonly LocalSession s;

	private readonly Dictionary<RestBench, ContactOccupancy> contacts = new Dictionary<RestBench, ContactOccupancy>(ReferenceComparer<RestBench>.Instance);

	private readonly Dictionary<RestBench, Collider2D[]> benchSensors = new Dictionary<RestBench, Collider2D[]>(ReferenceComparer<RestBench>.Instance);

	private float nextBenchScan;

	private readonly RestBench?[] restedAt = new RestBench[8];

	private readonly Action<PlayerSlot, int, int> releaseSeatBody;

	internal void Track(InteractableBase source, PlayerSlot p, Fsm machine)
	{
		if (!s.Bound || contacts.Count == 0 || !(machine.Owner is PlayMakerFSM playMakerFSM) || !playMakerFSM)
		{
			return;
		}
		RestBench restBench = null;
		foreach (KeyValuePair<RestBench, ContactOccupancy> contact in contacts)
		{
			if ((bool)contact.Key && (contact.Key.gameObject == playMakerFSM.gameObject || contact.Key.transform.parent == playMakerFSM.transform))
			{
				restBench = contact.Key;
				break;
			}
		}
		if (!restBench)
		{
			return;
		}
		object obj = s.InteractionRouting.Token(source);
		for (int num = seatGroups.Count - 1; num >= 0; num--)
		{
			if (seatGroups[num].Bench == restBench)
			{
				if (seatGroups[num].Token == obj)
				{
					return;
				}
				EndGroup(seatGroups[num]);
				seatGroups.RemoveAt(num);
			}
		}
		Group obj2 = new Group
		{
			Bench = restBench,
			Source = source,
			Native = p,
			Identity = new ActorPreparation(s, p),
			Machine = machine,
			Token = obj
		};
		seatGroups.Add(obj2);
		obj2.Held = s.InteractionRouting.PaneOpened(restBench, machine, new object[1] { machine });
	}

	internal bool OwnsRestBlocker(InteractableBase? blocker)
	{
		if ((object)blocker == null)
		{
			return false;
		}
		foreach (Group seatGroup in seatGroups)
		{
			if (seatGroup.Identity.Current && seatGroup.Native.Data.atBench && ((object)seatGroup.Source == blocker || (object)seatGroup.Bench == blocker))
			{
				return true;
			}
		}
		return false;
	}

	internal PlayerSlot? BenchOwner(Fsm machine)
	{
		foreach (Group seatGroup in seatGroups)
		{
			if (seatGroup.Held && seatGroup.Machine == machine && seatGroup.Identity.Current && seatGroup.Native.Requested && s.InteractionRouting.Token(seatGroup.Source) == seatGroup.Token)
			{
				return seatGroup.Native;
			}
		}
		return null;
	}

	internal GameObject? BenchTarget(Fsm machine, GameObject? target, Func<PlayerSlot, GameObject>? body = null)
	{
		PlayerSlot playerSlot = BenchOwner(machine);
		if (playerSlot == null || playerSlot.Index == 0 || (object)target == null || !s.IsCurrent(s.Primary))
		{
			return target;
		}
		if (body == null)
		{
			body = (PlayerSlot p) => p.Hero.gameObject;
		}
		if ((object)target != body(s.Primary))
		{
			return target;
		}
		return body(playerSlot);
	}

	internal void ObserveBenchPlacement(Fsm machine, Transform placed)
	{
		PlayerSlot playerSlot = BenchOwner(machine);
		if (playerSlot == null || !playerSlot.Hero || (object)placed != playerSlot.Hero.transform)
		{
			return;
		}
		foreach (Group seatGroup in seatGroups)
		{
			if (seatGroup.Machine == machine && !seatGroup.Started && seatGroup.Native == playerSlot)
			{
				Vector3 position = placed.position;
				if (PartyMath.Finite(position.x) && PartyMath.Finite(position.y))
				{
					seatGroup.Origin = position;
					seatGroup.NativeSnap = true;
				}
				break;
			}
		}
	}

	private void TickSeats()
	{
		PlayerSlot[] slots;
		for (int num = seatGroups.Count - 1; num >= 0; num--)
		{
			Group obj = seatGroups[num];
			if (!obj.Bench || !obj.Bench.isActiveAndEnabled || !obj.Identity.Current || !obj.Native.Requested)
			{
				EndGroup(obj);
				seatGroups.RemoveAt(num);
			}
			else
			{
				if (!obj.Started && obj.Native.Data.atBench)
				{
					obj.Started = true;
					Vector3 position = obj.Native.Hero.transform.position;
					float x = (obj.NativeSnap ? obj.Origin.x : BenchCenterX(obj.Bench, position.x));
					obj.Origin = position;
					obj.Origin.x = x;
					obj.Width = 0.72f;
					slots = s.Slots;
					foreach (PlayerSlot playerSlot in slots)
					{
						if (playerSlot.Requested && playerSlot.Ready && s.IsCurrent(playerSlot))
						{
							s.Landing.Shape(playerSlot, out var size, out var _);
							obj.Width = Mathf.Max(obj.Width, size.x);
						}
					}
					obj.Layout.Reserve(obj.Native.Index + 1);
				}
				if (!obj.Started && (s.InteractionRouting.Token(obj.Source) != obj.Token || s.InteractionRouting.CompletedActivation(obj.Source, obj.Token)))
				{
					EndGroup(obj);
					seatGroups.RemoveAt(num);
				}
				else if (obj.Started && !obj.Native.Data.atBench)
				{
					slots = s.Slots;
					foreach (PlayerSlot playerSlot2 in slots)
					{
						if (seats[playerSlot2.Index]?.Group == obj)
						{
							LeaveSeat(playerSlot2);
						}
					}
					if (NativeExitReady(obj.Native.Hero.controlReqlinquished, Accepts.Get(obj.Native.Hero), obj.Machine.ActiveStateName))
					{
						EndGroup(obj);
						seatGroups.RemoveAt(num);
					}
				}
				else if (obj.Started && s.GameplayAllowed && !s.Sequences.Cinematic && !s.Transports.Busy)
				{
					slots = s.Slots;
					foreach (PlayerSlot playerSlot3 in slots)
					{
						if (playerSlot3.Requested && !playerSlot3.Data.isInventoryOpen && !s.Inventory.Active && playerSlot3 != obj.Native && seats[playerSlot3.Index] == null && InRange(obj, playerSlot3) && playerSlot3.Alive && playerSlot3.Connected && !playerSlot3.Suspended && !playerSlot3.WaitingForExit && !playerSlot3.Data.atBench && !playerSlot3.Hero.controlReqlinquished && !playerSlot3.Hero.cState.transitioning && !playerSlot3.Hero.cState.isInCutsceneMovement && !playerSlot3.Hero.IsInputBlocked() && !s.Rescue.IsGhost(playerSlot3) && !s.PanelInput.Blocked(playerSlot3.Index, playerSlot3.Actions) && playerSlot3.Actions.Up.WasPressed)
						{
							JoinSeat(obj, playerSlot3);
						}
					}
				}
			}
		}
		slots = s.Slots;
		foreach (PlayerSlot playerSlot4 in slots)
		{
			Seat seat = seats[playerSlot4.Index];
			if (seat == null)
			{
				continue;
			}
			if (!seat.Identity.Current || !playerSlot4.Alive || !playerSlot4.Connected || playerSlot4.Suspended || playerSlot4.WaitingForExit || !seat.Group.Started || !seat.Group.Native.Data.atBench)
			{
				LeaveSeat(playerSlot4);
			}
			else
			{
				if (!s.GameplayAllowed || s.PanelOpen || !s.MenuInput.Allows(playerSlot4))
				{
					continue;
				}
				if (!playerSlot4.Actions.Up.IsPressed && !playerSlot4.Actions.Jump.IsPressed && !playerSlot4.Actions.Attack.IsPressed)
				{
					seat.Armed = true;
				}
				if (seat.Armed && (playerSlot4.Actions.Up.WasPressed || playerSlot4.Actions.Jump.WasPressed || playerSlot4.Actions.Attack.WasPressed || playerSlot4.Actions.MoveVector.Value.sqrMagnitude > 0.2f))
				{
					LeaveSeat(playerSlot4);
					continue;
				}
				using (s.Context.Enter(playerSlot4))
				{
					if (HeroController.ControlVersion != seat.Control || playerSlot4.Hero.AnimationControlVersion != seat.Animation)
					{
						LeaveSeat(playerSlot4);
					}
					else
					{
						playerSlot4.Hero.ResetVelocity();
					}
				}
			}
		}
	}

	internal static bool NativeExitReady(bool relinquished, bool accepts, string? state)
	{
		bool flag = !relinquished & accepts;
		if (flag)
		{
			bool flag2;
			switch (state)
			{
			case "Get Off":
			case "Regain Control":
			case "Close Anim":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = !flag2;
		}
		return flag;
	}

	internal void PrepareExit()
	{
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			Seat? obj = seats[playerSlot.Index];
			if (obj != null && obj.Identity.Current && playerSlot.Data.atBench)
			{
				LeaveSeat(playerSlot);
			}
		}
		Group[] array = seatGroups.ToArray();
		foreach (Group obj2 in array)
		{
			if (!obj2.ExitRequested && obj2.Identity.Current && obj2.Native.Data.atBench && BenchOwner(obj2.Machine) == obj2.Native)
			{
				obj2.ExitRequested = RequestGetOff(obj2.Native, obj2.Machine);
			}
		}
		PlayerSlot primary = s.Primary;
		if (!primary.Data.atBench || !s.IsCurrent(primary))
		{
			return;
		}
		FindBenches();
		foreach (KeyValuePair<RestBench, Collider2D[]> benchSensor in benchSensors)
		{
			if (!ActiveBench(benchSensor.Key, primary) || !WithinEquipmentReach(benchSensor.Key, benchSensor.Value, primary.Hero.transform.position))
			{
				continue;
			}
			Transform parent = benchSensor.Key.transform.parent;
			PlayMakerFSM[] componentsInChildren = (parent ? parent.gameObject : benchSensor.Key.gameObject).GetComponentsInChildren<PlayMakerFSM>(includeInactive: true);
			foreach (PlayMakerFSM playMakerFSM in componentsInChildren)
			{
				if ((bool)playMakerFSM && playMakerFSM.isActiveAndEnabled)
				{
					Fsm fsm = playMakerFSM.Fsm;
					if (NativeControlOwners.TryOwner(s, fsm, out PlayerSlot player) && player == primary && RequestGetOff(primary, fsm))
					{
						return;
					}
				}
			}
		}
	}

	private bool RequestGetOff(PlayerSlot player, Fsm machine)
	{
		bool flag = machine.Name != "Bench Control" || string.IsNullOrEmpty(machine.ActiveStateName);
		if (!flag)
		{
			bool flag2;
			switch (machine.ActiveStateName)
			{
			case "Get Off":
			case "Close Anim":
			case "Regain Control":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = flag2;
		}
		if (flag || machine.GetState("Get Off") == null)
		{
			return false;
		}
		using (s.Context.Enter(player))
		{
			machine.SetState("Get Off");
			s.ReportFlow("bench", "requested native get-off for party exit", player.Index + 1);
			return true;
		}
	}

	private bool InRange(Group group, PlayerSlot p)
	{
		if (!p.Ready || !s.IsCurrent(p) || !p.Hero)
		{
			return false;
		}
		if (contacts.TryGetValue(group.Bench, out ContactOccupancy value) && value.Contains(p.Handle))
		{
			return true;
		}
		Vector3 vector = p.Hero.transform.position - group.Origin;
		if (p.Hero.cState.onGround)
		{
			return BenchSeatLayout.InReach(vector.x, vector.y, 3.4000000953674316, 1.25);
		}
		return false;
	}

	private bool FitsBeside(Seat other, PlayerSlot p, Vector3 point)
	{
		if (!other.Identity.Current || !other.Player.Hero)
		{
			return true;
		}
		s.Landing.Shape(other.Player, out var size, out var offset);
		s.Landing.Shape(p, out var size2, out var offset2);
		Vector2 vector = (Vector2)point + offset2;
		Vector2 vector2 = (Vector2)(other.FloorAligned ? other.StandingPoint : other.Player.Hero.transform.position) + offset;
		return !LandingSpace.Overlaps(vector.x, vector.y, size2.x, size2.y, vector2.x, vector2.y, size.x, size.y, 0.12);
	}

	private void JoinSeat(Group g, PlayerSlot p)
	{
		ActorPreparation identity = new ActorPreparation(s, p);
		using (s.Context.Enter(p))
		{
			identity.Require();
			tk2dSpriteAnimator animator = p.Hero.GetComponent<tk2dSpriteAnimator>();
			if (!animator)
			{
				return;
			}
			tk2dSpriteAnimationClip sit = animator.GetClipByName("Sit");
			string floor = ((animator.GetClipByName("Sit Ground") != null) ? "Sit Ground" : "Sit");
			Vector3 nativeAt = g.Native.Hero.transform.position;
			Vector3 first = nativeAt;
			first.x = (float)BenchSeatLayout.FirstSeatX(nativeAt.x, g.Origin.x, g.Width);
			Vector3 point = g.Origin;
			int num = g.Layout.Reserve(p.Index + 1, (int place) =>
			{
				float num2 = (float)BenchSeatLayout.Offset(place, g.Width);
				if (BenchSeatLayout.OnBench(place))
				{
					if (sit == null || (!g.Positioned && !s.Landing.Clear(first, g.Native, shareFloor: true, 0f, standingContact: true)))
					{
						return false;
					}
					point = g.Origin;
					point.x += num2;
					point.y = nativeAt.y;
					point.z = p.Hero.transform.position.z;
					if ((g.Positioned ? nativeAt.x : first.x) - point.x < g.Width || !s.Landing.Clear(point, p, shareFloor: true, 0f, standingContact: true))
					{
						return false;
					}
				}
				else
				{
					if (animator.GetClipByName(floor) == null || !s.Landing.BenchPoint(g.Native, p, g.Origin.x + num2 - g.Native.Hero.transform.position.x, out point))
					{
						return false;
					}
					if (Mathf.Abs(point.y - g.Origin.y) > 2.2f)
					{
						return false;
					}
				}
				Seat[] array2 = seats;
				foreach (Seat seat2 in array2)
				{
					if (seat2 != null && seat2.Group == g && !FitsBeside(seat2, p, point))
					{
						return false;
					}
				}
				return true;
			});
			if (num < 0)
			{
				LocalSession localSession = s;
				Vector3 origin = g.Origin;
				localSession.ReportFlow("bench", "no clear seat at " + origin.ToString(), p.Index + 1);
				return;
			}
			string name = (BenchSeatLayout.OnBench(num) ? "Sit" : floor);
			Seat seat = new Seat
			{
				Group = g,
				Player = p,
				Identity = identity,
				Number = num,
				StandingPoint = point
			};
			seats[p.Index] = seat;
			try
			{
				seat.Control = HeroController.ControlVersion + 1;
				p.Hero.RelinquishControl();
				identity.Require();
				if (seats[p.Index] != seat)
				{
					return;
				}
				if (HeroController.ControlVersion != seat.Control)
				{
					throw new InvalidOperationException("Bench controls changed during entry");
				}
				seat.Animation = p.Hero.AnimationControlVersion + 1;
				p.Hero.StopAnimationControlVersioned();
				identity.Require();
				if (seats[p.Index] != seat)
				{
					return;
				}
				if (p.Hero.AnimationControlVersion != seat.Animation)
				{
					throw new InvalidOperationException("Bench animation changed during entry");
				}
				seat.Body = p.Hero.Body;
				seat.Simulated = p.Simulation.Desired(seat.Body.simulated);
				seat.PhysicsHeld = true;
				s.SetSimulation(p, value: false);
				identity.Require();
				if (seats[p.Index] != seat)
				{
					return;
				}
				p.Hero.transform.position = point;
				p.Hero.ResetVelocity();
				p.Data.atBench = true;
				animator.Play(name);
				if (!BenchSeatLayout.OnBench(num))
				{
					AlignFloorSeat(seat);
					point = p.Hero.transform.position;
				}
				p.Hero.RefillAll();
				if (p.Data.UnlockSilkFinalCutscene)
				{
					RefillSilk(p);
				}
				identity.Require();
				if (seats[p.Index] != seat)
				{
					return;
				}
				ToolItemManager.TryReplenishTools(doReplenish: true, ToolItemManager.ReplenishMethod.BenchSilent);
				identity.Require();
				if (seats[p.Index] == seat)
				{
					s.Save(p);
					if (BenchSeatLayout.OnBench(num) && !g.Positioned && g.Identity.Current && g.Native.Data.atBench)
					{
						SetSeatX(g.Native, first.x);
						g.Positioned = true;
					}
					LocalSession localSession2 = s;
					string[] array = new string[10]
					{
						"joined seat=",
						num.ToString(),
						" surface=",
						(num < 2) ? "bench" : "floor",
						" at=",
						null,
						null,
						null,
						null,
						null
					};
					Vector3 origin = point;
					array[5] = origin.ToString();
					array[6] = " centerX=";
					array[7] = g.Origin.x.ToString();
					array[8] = " first=";
					array[9] = g.Native.Hero.transform.position.ToString();
					localSession2.ReportFlow("bench", string.Concat(array), p.Index + 1);
				}
			}
			catch
			{
				LeaveSeat(p);
				throw;
			}
		}
	}

	private void AlignFloorSeat(Seat seat)
	{
		PlayerSlot player = seat.Player;
		s.Landing.Shape(player, out var size, out var offset);
		float floor = (s.Landing.FestivalSupport(player, seat.StandingPoint, out var floor2) ? floor2 : (seat.StandingPoint.y + offset.y - size.y * 0.5f - 0.06f));
		seat.SeatedPoint = GroundSitting.Place(player.Hero, seat.StandingPoint, floor, size.y);
		seat.FloorAligned = true;
		player.Hero.transform.position = seat.SeatedPoint;
	}

	private static void SetSeatX(PlayerSlot player, float x)
	{
		Vector3 position = player.Hero.transform.position;
		position.x = x;
		player.Hero.transform.position = position;
	}

	private void LeaveSeat(PlayerSlot p)
	{
		Seat seat = seats[p.Index];
		if (seat == null)
		{
			return;
		}
		seats[p.Index] = null;
		seat.Group.Layout.Release(p.Index + 1);
		if (!seat.Identity.Current)
		{
			return;
		}
		p.Data.atBench = false;
		using (s.Context.Enter(p))
		{
			if (seat.PhysicsHeld && (bool)seat.Body && (bool)p.Hero.Body && (object)seat.Body == p.Hero.Body && HeroController.ControlVersion == seat.Control && !p.Hero.cState.transitioning && !p.Hero.cState.isInCutsceneMovement)
			{
				if (seat.FloorAligned && (p.Hero.transform.position - seat.SeatedPoint).sqrMagnitude < 0.0025f)
				{
					p.Hero.transform.position = seat.StandingPoint;
				}
				s.SetSimulation(p, seat.Simulated);
			}
			releaseSeatBody(p, seat.Control, seat.Animation);
			if (seat.Identity.Current)
			{
				p.Actions.ClearInputState();
				Array.Clear(p.Queue, 0, p.Queue.Length);
				p.ForceDreamRepress = true;
				s.ReportFlow("bench", "left custom seat=" + seat.Number, p.Index + 1);
			}
		}
	}

	private void ReleaseNativeSeat(PlayerSlot p, int control, int animation)
	{
		ActorPreparation actorPreparation = new ActorPreparation(s, p);
		HeroController hero = p.Hero;
		if ((bool)hero)
		{
			hero.StartAnimationControl(animation);
			if (actorPreparation.Current && HeroController.ControlVersion == control && hero.controlReqlinquished && !hero.IsBlocked(HeroLockStates.ControlLocked) && !hero.cState.transitioning && !hero.cState.isInCutsceneMovement)
			{
				hero.RegainControl(allowInput: false);
			}
		}
	}

	private void EndGroup(Group group)
	{
		bool started = group.Started;
		group.Started = false;
		try
		{
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				if (seats[playerSlot.Index]?.Group == group)
				{
					LeaveSeat(playerSlot);
				}
			}
		}
		finally
		{
			if (group.Held)
			{
				group.Held = false;
				s.InteractionRouting.ReleaseBench(group.Bench, group.Machine, group.Token, started);
			}
		}
	}

	internal PartyBenches(LocalSession session, Action<PlayerSlot, int, int>? releaseSeatBody = null)
	{
		s = session;
		this.releaseSeatBody = releaseSeatBody ?? new Action<PlayerSlot, int, int>(ReleaseNativeSeat);
	}

	internal void Contact(RestBench bench, PlayerSlot p, Collider2D collider, bool enter)
	{
		if (!contacts.TryGetValue(bench, out ContactOccupancy value))
		{
			value = (contacts[bench] = new ContactOccupancy(s.Registry));
			RememberSensors(bench);
			if (s.Primary.Ready && (bool)s.Primary.Hero)
			{
				Collider2D[] components = s.Primary.Hero.GetComponents<Collider2D>();
				foreach (Collider2D collider2D in components)
				{
					Collider2D[] components2 = bench.GetComponents<Collider2D>();
					foreach (Collider2D collider2D2 in components2)
					{
						if ((bool)collider2D && (bool)collider2D2 && collider2D2.IsTouching(collider2D))
						{
							value.Enter(s.Primary.Handle, collider2D.GetInstanceID());
						}
					}
				}
			}
		}
		if (enter)
		{
			value.Enter(p.Handle, collider.GetInstanceID());
		}
		else
		{
			value.Exit(p.Handle, collider.GetInstanceID());
		}
	}

	private RestBench? Shared(PlayerSlot p)
	{
		foreach (Group seatGroup in seatGroups)
		{
			if (seatGroup.Started && (bool)seatGroup.Bench && seatGroup.Identity.Current && seatGroup.Native.Data.atBench && (seatGroup.Native == p || seats[p.Index]?.Group == seatGroup || InRange(seatGroup, p)))
			{
				return seatGroup.Bench;
			}
		}
		if (!s.Primary.Data.atBench)
		{
			return null;
		}
		foreach (KeyValuePair<RestBench, ContactOccupancy> contact in contacts)
		{
			if ((bool)contact.Key && contact.Key.isActiveAndEnabled && contact.Value.Contains(s.Primary.Handle) && contact.Value.Contains(p.Handle))
			{
				return contact.Key;
			}
		}
		return null;
	}

	internal bool CanUse(PlayerSlot p)
	{
		if (!p.Data.atBench)
		{
			return Shared(p);
		}
		return true;
	}

	private void RememberSensors(RestBench bench)
	{
		if (!benchSensors.ContainsKey(bench))
		{
			benchSensors.Add(bench, bench.GetComponents<Collider2D>());
		}
	}

	private void FindBenches()
	{
		float unscaledTime = Time.unscaledTime;
		if (unscaledTime < nextBenchScan)
		{
			return;
		}
		nextBenchScan = unscaledTime + 2f;
		RestBench[] array = UnityEngine.Object.FindObjectsByType<RestBench>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
		foreach (RestBench restBench in array)
		{
			if ((bool)restBench && restBench.gameObject.scene == s.Primary.Hero.gameObject.scene)
			{
				RememberSensors(restBench);
			}
		}
	}

	private static bool ActiveBench(RestBench bench, PlayerSlot p)
	{
		if ((bool)bench && bench.isActiveAndEnabled)
		{
			return bench.gameObject.scene == p.Hero.gameObject.scene;
		}
		return false;
	}

	private bool WithinEquipmentReach(RestBench bench, Collider2D[] sensors, Vector3 position)
	{
		foreach (Collider2D collider2D in sensors)
		{
			if ((bool)collider2D && collider2D.isActiveAndEnabled && collider2D.isTrigger)
			{
				Vector2 vector = collider2D.ClosestPoint(position);
				if (BenchSeatLayout.InReach(vector.x - position.x, vector.y - position.y, 4.0, 1.649999976158142))
				{
					return true;
				}
			}
		}
		Vector3 vector2 = bench.transform.position - position;
		return BenchSeatLayout.InReach(vector2.x, vector2.y, 4.0, 1.649999976158142);
	}

	private float BenchCenterX(RestBench bench, float fallback)
	{
		RememberSensors(bench);
		Collider2D[] array = benchSensors[bench];
		foreach (Collider2D collider2D in array)
		{
			if ((bool)collider2D && collider2D.isActiveAndEnabled && collider2D.isTrigger && Mathf.Abs(collider2D.bounds.center.x - fallback) <= 2.4f)
			{
				return collider2D.bounds.center.x;
			}
		}
		float x = bench.transform.position.x;
		if (!(Mathf.Abs(x - fallback) <= 2.4f))
		{
			return fallback;
		}
		return x;
	}

	internal bool PartyNear()
	{
		if (!s.Bound || !s.Primary.Hero)
		{
			return false;
		}
		FindBenches();
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (!playerSlot.Requested || !playerSlot.Ready || !playerSlot.Connected || playerSlot.Suspended || playerSlot.WaitingForExit || !s.IsCurrent(playerSlot) || !playerSlot.Alive || s.Rescue.IsGhost(playerSlot))
			{
				continue;
			}
			if (playerSlot.Data.atBench)
			{
				return true;
			}
			Vector3 position = playerSlot.Hero.transform.position;
			foreach (KeyValuePair<RestBench, Collider2D[]> benchSensor in benchSensors)
			{
				if (ActiveBench(benchSensor.Key, playerSlot) && ((contacts.TryGetValue(benchSensor.Key, out ContactOccupancy value) && value.Contains(playerSlot.Handle)) || WithinEquipmentReach(benchSensor.Key, benchSensor.Value, position)))
				{
					return true;
				}
			}
		}
		return false;
	}

	internal void Tick()
	{
		TickSeats();
		if (!s.GameplayAllowed)
		{
			return;
		}
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (!playerSlot.Alive || !playerSlot.Connected || playerSlot.Suspended || playerSlot.WaitingForExit || s.Rescue.IsGhost(playerSlot))
			{
				continue;
			}
			if (playerSlot.Data.atBench)
			{
				s.Recovery.RestAtBench(playerSlot);
			}
			RestBench restBench = Shared(playerSlot);
			if (!restBench)
			{
				restedAt[playerSlot.Index] = null;
			}
			else
			{
				if (!(restedAt[playerSlot.Index] != restBench))
				{
					continue;
				}
				restedAt[playerSlot.Index] = restBench;
				using (s.Context.Enter(playerSlot))
				{
					if (!playerSlot.Data.atBench)
					{
						playerSlot.Hero.MaxHealthKeepBlue();
					}
					RefillSilk(playerSlot);
				}
			}
		}
	}

	private static void RefillSilk(PlayerSlot p)
	{
		p.Hero.RefillSilkToMaxSilent();
		if (p.Data.UnlockSilkFinalCutscene)
		{
			int num = (p.Data.IsAnyCursed ? 3 : (p.Data.IsSilkSpoolBroken ? 9 : p.Data.silkMax)) + p.Data.CurrentSilkMax - p.Data.silk - p.Data.silk;
			if (num > 0)
			{
				p.Hero.AddSilk(num, heroEffect: false);
			}
		}
	}

	internal void Rest(PlayerSlot p, bool save = true)
	{
		using (s.Context.Enter(p))
		{
			string text = PlayerEquipment.Restriction(p);
			if (text.Length > 0)
			{
				throw new InvalidOperationException(text);
			}
			if (!PlayerEquipment.CanChange(s, p) || !CanUse(p))
			{
				throw new InvalidOperationException("Acerca esta Hornet al banco para descansar.");
			}
			p.Hero.RefillAll();
			if (p.Data.UnlockSilkFinalCutscene)
			{
				RefillSilk(p);
			}
			ToolItemManager.TryReplenishTools(doReplenish: true, ToolItemManager.ReplenishMethod.BenchSilent);
			if (save)
			{
				s.Save(p);
			}
		}
	}

	internal void Retire(PlayerSlot p)
	{
		LeaveSeat(p);
		foreach (ContactOccupancy value in contacts.Values)
		{
			value.Retire(p.Handle);
		}
		restedAt[p.Index] = null;
	}

	internal void Clear()
	{
		List<Exception> list = null;
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot p in slots)
		{
			try
			{
				LeaveSeat(p);
			}
			catch (Exception item)
			{
				(list ?? (list = new List<Exception>())).Add(item);
			}
		}
		foreach (Group seatGroup in seatGroups)
		{
			try
			{
				EndGroup(seatGroup);
			}
			catch (Exception item2)
			{
				(list ?? (list = new List<Exception>())).Add(item2);
			}
		}
		seatGroups.Clear();
		contacts.Clear();
		benchSensors.Clear();
		nextBenchScan = 0f;
		Array.Clear(restedAt, 0, 8);
		if (list != null)
		{
			throw new AggregateException("Bench seats cleanup", list);
		}
	}
}
