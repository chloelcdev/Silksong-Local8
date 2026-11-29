using System;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyRoomArrival
{
	private sealed class Seat
	{
		internal readonly PlayerSlot Player;

		internal readonly DepartureMotion Motion;

		private readonly PlayerData data;

		private readonly HeroActions actions;

		internal GameObject? Staged;

		internal ActorPreparation Body;

		internal bool Holding;

		internal bool Following;

		internal bool Grounded;

		internal bool Faulted;

		internal float Offset;

		internal bool Current
		{
			get
			{
				if (Player.Requested && Player.Data == data)
				{
					return Player.Actions == actions;
				}
				return false;
			}
		}

		internal bool Available
		{
			get
			{
				if (Current && Player.Connected && !Player.Down && !Player.Suspended && !Player.WaitingForExit)
				{
					return Player.Error.Length == 0;
				}
				return false;
			}
		}

		internal bool Waiting
		{
			get
			{
				if (Current && !Player.Ready && !Player.Initializing && !Player.Down && !Player.WaitingForExit)
				{
					return Player.Error.Length == 0;
				}
				return false;
			}
		}

		internal bool CanPrepare
		{
			get
			{
				if (Waiting)
				{
					return Available;
				}
				return false;
			}
		}

		internal Seat(PlayerSlot p, DepartureMotion motion)
		{
			Player = p;
			Motion = motion;
			data = p.Data;
			actions = p.Actions;
		}
	}

	private sealed class Trip
	{
		internal readonly SceneLoad Load;

		internal readonly int Source;

		internal readonly ActorPreparation Primary;

		internal readonly Seat?[] Seats = new Seat[8];

		internal TransitionPoint? Gate;

		internal RoomEntryPose Entrance;

		internal int Direction;

		internal bool Positioned;

		internal bool Revealing;

		internal bool WarmFailed;

		internal bool Fallback;

		internal bool RetryClosed;

		internal float AirborneElapsed;

		internal int WarmFrame = -1;

		internal int Warmed;

		internal int Activated;

		internal Trip(SceneLoad load, int source, ActorPreparation primary)
		{
			Load = load;
			Source = source;
			Primary = primary;
		}
	}

	private const float AirborneRetrySeconds = 0.35f;

	private readonly LocalSession session;

	private readonly RoomArrivalWorld world;

	private Trip? trip;

	private readonly (TransitionPoint? Gate, ActorPreparation Actor)[] arrivingThrough = new (TransitionPoint, ActorPreparation)[8];

	internal PartyRoomArrival(LocalSession session, RoomArrivalWorld? world = null)
	{
		this.session = session;
		this.world = world ?? new RoomArrivalWorld(session);
	}

	internal DepartureMotion[] CaptureDepartures()
	{
		DepartureMotion[] array = new DepartureMotion[session.Slots.Length];
		PlayerSlot[] slots = session.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Index > 0 && playerSlot.Requested && playerSlot.Ready && playerSlot.Connected && session.IsCurrent(playerSlot))
			{
				try
				{
					array[playerSlot.Index] = world.Departure(playerSlot);
				}
				catch (Exception e)
				{
					world.Error(playerSlot, "movimiento de salida", e);
				}
			}
		}
		return array;
	}

	internal void BeginLoad(DepartureMotion[]? motions = null)
	{
		SceneLoad load = world.Load;
		if (!world.Loading || load == null || this.trip?.Load == load)
		{
			return;
		}
		Trip trip = new Trip(load, world.Scene.Handle, new ActorPreparation(session, session.Primary));
		PlayerSlot[] slots = session.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Index > 0 && playerSlot.Requested)
			{
				trip.Seats[playerSlot.Index] = new Seat(playerSlot, (motions != null) ? motions[playerSlot.Index] : default(DepartureMotion));
			}
		}
		if (Array.Exists(trip.Seats, (Seat seat) => seat != null))
		{
			this.trip = trip;
		}
	}

	private bool Current(Trip run)
	{
		if (trip == run && session.Bound && LocalSession.Active == session && run.Primary.Current)
		{
			return world.Load == run.Load;
		}
		return false;
	}

	internal bool LoadedDestination(int handle, string name)
	{
		Trip trip = this.trip;
		if (trip != null && Current(trip) && handle != trip.Source)
		{
			return string.Equals(name, trip.Load.TargetSceneName, StringComparison.Ordinal);
		}
		return false;
	}

	internal void Warm(int frame)
	{
		Trip trip = this.trip;
		if (trip == null || !Current(trip) || trip.Fallback || trip.WarmFrame == frame || world.Paused)
		{
			return;
		}
		trip.WarmFrame = frame;
		if (trip.Positioned)
		{
			if (!trip.RetryClosed)
			{
				ActivateWaiting(trip, 1);
			}
		}
		else
		{
			if (!world.Loading || trip.WarmFailed || trip.Load.WaitForFade || trip.Load.SceneLoadInfo.PreventCameraFadeOut)
			{
				return;
			}
			Seat[] seats = trip.Seats;
			foreach (Seat seat in seats)
			{
				if (seat == null || !seat.CanPrepare || world.Exists(seat.Staged))
				{
					continue;
				}
				try
				{
					GameObject gameObject = world.Prepare();
					if ((object)gameObject != null)
					{
						if (!Current(trip) || !seat.CanPrepare || trip.Seats[seat.Player.Index] != seat)
						{
							world.Destroy(gameObject);
							break;
						}
						seat.Staged = gameObject;
						trip.Warmed++;
					}
					break;
				}
				catch (Exception e)
				{
					trip.WarmFailed = true;
					world.Error(seat.Player, "preparación", e);
					break;
				}
			}
		}
	}

	internal void Expect(HeroController hero, TransitionPoint gate, bool customFade, bool skip)
	{
		Trip trip = this.trip;
		if (!((trip == null || trip.Fallback || (object)trip.Gate != null) | customFade | skip) && !trip.Load.SceneLoadInfo.PreventCameraFadeOut && (object)hero == session.Primary.Hero && AtDestination(trip) && world.CanFollow && world.StandardGate(gate))
		{
			trip.Gate = gate;
		}
	}

	internal void Positioned(HeroController hero)
	{
		Trip trip = this.trip;
		if (trip != null && !trip.Positioned && (object)trip.Gate != null && (object)hero == session.Primary.Hero && AtDestination(trip) && world.CanFollow && world.AtGate(trip.Gate))
		{
			RoomEntryPose entrance = world.LeaderPose();
			if (entrance.Valid)
			{
				trip.Entrance = entrance;
				trip.Direction = world.EntryDirection(trip.Gate);
				trip.Positioned = true;
			}
		}
	}

	internal void BeforeReveal()
	{
		Trip trip = this.trip;
		if (trip == null || !trip.Positioned || trip.Revealing || !AtDestination(trip) || !world.CanFollow)
		{
			return;
		}
		if (trip.Direction != 0 && world.AtGate(trip.Gate))
		{
			RoomEntryPose entrance = world.LeaderPose();
			if (entrance.Valid && Math.Abs(entrance.Position.x - trip.Entrance.Position.x) <= 2.5f)
			{
				trip.Entrance = entrance;
			}
		}
		trip.Revealing = true;
		int activated = trip.Activated;
		ActivateWaiting(trip, 7, atReveal: true);
		if (Current(trip))
		{
			session.ReportFlow("arrival", trip.Load.TargetSceneName + " warmed=" + trip.Warmed + " before-fade=" + activated + " at-fade=" + (trip.Activated - activated));
		}
	}

	private void ActivateWaiting(Trip run, int budget, bool atReveal = false)
	{
		if ((object)run.Gate == null || !AtDestination(run) || !world.CanFollow)
		{
			return;
		}
		RoomEntryPose pose = EntryPose(run);
		if (!pose.Valid)
		{
			return;
		}
		if (!atReveal && run.Revealing && world.Ready && pose.Grounded && run.Direction == 0)
		{
			run.RetryClosed = true;
			return;
		}
		bool flag = false;
		Seat[] seats = run.Seats;
		foreach (Seat seat in seats)
		{
			if (seat == null || !seat.CanPrepare)
			{
				continue;
			}
			if (!AtDestination(run) || !world.CanFollow || budget == 0)
			{
				break;
			}
			PlayerSlot player = seat.Player;
			try
			{
				if (world.Exists(seat.Staged))
				{
					goto IL_012a;
				}
				if (flag)
				{
					continue;
				}
				GameObject gameObject = world.Prepare();
				if ((object)gameObject == null)
				{
					flag = true;
					continue;
				}
				if (!Current(run) || !seat.CanPrepare || run.Seats[player.Index] != seat)
				{
					world.Destroy(gameObject);
					continue;
				}
				seat.Staged = gameObject;
				goto IL_012a;
				IL_012a:
				seat.Offset = world.Offset(player, pose);
				if (Current(run) && seat.CanPrepare && run.Seats[player.Index] == seat)
				{
					GameObject staged = seat.Staged;
					seat.Staged = null;
					seat.Holding = true;
					budget--;
					world.Activate(player, staged, AtOffset(pose, seat.Offset));
					if (Current(run) && seat.Body.Current && run.Seats[player.Index] == seat)
					{
						run.Activated++;
					}
				}
			}
			catch (Exception e)
			{
				world.Error(player, "activación", e);
				if (run.Seats[player.Index] == seat)
				{
					Forget(player);
				}
			}
		}
	}

	private bool AtDestination(Trip run)
	{
		(int, string) scene = world.Scene;
		if (Current(run) && scene.Item1 != run.Source)
		{
			return string.Equals(scene.Item2, run.Load.TargetSceneName, StringComparison.Ordinal);
		}
		return false;
	}

	internal void Activating(PlayerSlot p)
	{
		Trip? trip = this.trip;
		Seat seat = ((trip != null) ? trip.Seats[p.Index] : null);
		if (seat != null && seat.Holding)
		{
			seat.Body = new ActorPreparation(session, p);
		}
	}

	internal bool Holds(PlayerSlot p)
	{
		if (p.Index > 0)
		{
			Trip? trip = this.trip;
			Seat seat = ((trip != null) ? trip.Seats[p.Index] : null);
			if (seat != null && seat.Holding && seat.Current)
			{
				return seat.Body.Current;
			}
		}
		return false;
	}

	internal void InitializationFailed(PlayerSlot p, Exception error)
	{
		if (Holds(p))
		{
			Seat seat = trip.Seats[p.Index];
			if (seat != null)
			{
				seat.Faulted = true;
				world.Error(p, "inicio del cuerpo", error);
			}
		}
	}

	internal void Present(float unscaledDelta = 0f)
	{
		ReleaseClearEntrances();
		Trip trip = this.trip;
		if (trip == null)
		{
			return;
		}
		if (!Current(trip))
		{
			Cancel(trip);
			return;
		}
		if (!trip.Positioned || trip.Fallback)
		{
			if (world.Ready)
			{
				Finish(trip);
			}
			return;
		}
		if (world.Paused)
		{
			return;
		}
		if ((object)trip.Gate == null || !AtDestination(trip) || !world.CanFollow)
		{
			Cancel(trip);
			return;
		}
		RoomEntryPose anchor = EntryPose(trip);
		if (!anchor.Valid)
		{
			Cancel(trip);
			return;
		}
		bool ready = world.Ready;
		if (ready && !trip.Revealing)
		{
			BeforeReveal();
		}
		if (!Current(trip))
		{
			return;
		}
		if (ready && trip.Revealing)
		{
			if (PartyMath.Finite(unscaledDelta) && unscaledDelta > 0f)
			{
				trip.AirborneElapsed += unscaledDelta;
			}
			bool num;
			if (trip.Direction != 0)
			{
				num = trip.AirborneElapsed >= 1.25f;
			}
			else
			{
				if (anchor.Grounded)
				{
					goto IL_011c;
				}
				num = trip.AirborneElapsed >= 0.35f;
			}
			if (num)
			{
				goto IL_011c;
			}
		}
		goto IL_0123;
		IL_011c:
		trip.RetryClosed = true;
		goto IL_0123;
		IL_0123:
		bool flag = !trip.Revealing;
		Seat[] seats = trip.Seats;
		foreach (Seat seat in seats)
		{
			if (seat == null || !seat.Holding)
			{
				continue;
			}
			if (!Current(trip))
			{
				return;
			}
			PlayerSlot player = seat.Player;
			if (!seat.Body.Current || !seat.Current)
			{
				Forget(player);
				continue;
			}
			if (!seat.Available || seat.Faulted)
			{
				bool num2 = !player.Connected && !seat.Faulted;
				Abort(seat);
				if (num2 && Current(trip) && !trip.RetryClosed && trip.Seats[player.Index] == null && seat.Waiting && (object)player.Hero == null)
				{
					trip.Seats[player.Index] = new Seat(player, seat.Motion);
				}
				continue;
			}
			if (!player.Ready)
			{
				flag = true;
				continue;
			}
			try
			{
				RoomEntryPose pose = seat.Motion.Enter(anchor, trip.Direction);
				Vector3 point = AtOffset(pose, seat.Offset);
				if (seat.Offset != 0f && !world.Space(player, anchor.Position, point))
				{
					seat.Offset = 0f;
					point = anchor.Position;
				}
				if (seat.Body.Current && Current(trip))
				{
					if (!ready || world.SafeToRelease(player, point) || world.EntrySpace(player, pose, trip.Direction, out point))
					{
						goto IL_03a0;
					}
					RoomEntryPose anchor2 = world.LeaderPose();
					RoomEntryPose roomEntryPose = seat.Motion.Enter(anchor2, trip.Direction);
					if (trip.Direction != 0 && roomEntryPose.Valid && world.EntrySpace(player, roomEntryPose, trip.Direction, out point))
					{
						pose = roomEntryPose;
						session.ReportFlow("arrival", "released at clear point on native entry route", player.Index + 1);
						goto IL_03a0;
					}
					if (trip.Direction != 0 && !trip.RetryClosed)
					{
						flag = true;
						continue;
					}
					session.ReportFlow("arrival", "fallback: entrance space blocked", player.Index + 1);
					Abort(seat);
				}
				goto end_IL_023d;
				IL_03a0:
				world.Align(player, pose, point, !seat.Following || seat.Grounded != pose.Grounded);
				seat.Following = true;
				seat.Grounded = anchor.Grounded;
				if (!seat.Body.Current || !Current(trip))
				{
					continue;
				}
				if (!seat.Available || seat.Faulted)
				{
					Abort(seat);
					continue;
				}
				if (!world.CanFollow)
				{
					Cancel(trip);
					return;
				}
				if (ready)
				{
					if (!trip.Gate.isADoor)
					{
						arrivingThrough[player.Index] = (Gate: trip.Gate, Actor: seat.Body);
					}
					world.Release(player, pose, point, trip.Gate);
					if (trip.Direction != 0)
					{
						session.ReportFlow("arrival", $"released side={trip.Direction} sprint={pose.Sprinting} vx={pose.Velocity.x:0.00}", player.Index + 1);
						if (!trip.Gate.isADoor && pose.Grounded && !pose.Sprinting && Mathf.Abs(pose.Velocity.x) < 0.5f)
						{
							GuestEntryWalk.Start(session, player, trip.Direction);
						}
					}
					if (seat.Body.Current && Current(trip))
					{
						seat.Holding = false;
					}
				}
				else
				{
					flag = true;
				}
				end_IL_023d:;
			}
			catch (Exception e)
			{
				world.Error(player, "colocación", e);
				Abort(seat);
			}
		}
		if (!flag && Current(trip) && (trip.RetryClosed || !Array.Exists(trip.Seats, (Seat seat2) => seat2?.Waiting ?? false)))
		{
			Finish(trip);
		}
	}

	internal bool WaitingForArrival(PlayerSlot p)
	{
		Trip trip = this.trip;
		if (trip != null && trip.Positioned && !trip.Fallback && !trip.RetryClosed && Current(trip))
		{
			return trip.Seats[p.Index]?.Waiting ?? false;
		}
		return false;
	}

	internal GameObject? TakePrepared(PlayerSlot p)
	{
		Trip trip = this.trip;
		if (trip != null && AtDestination(trip))
		{
			Seat seat = trip.Seats[p.Index];
			if (seat != null)
			{
				if (!seat.Current)
				{
					Forget(p);
					return null;
				}
				GameObject staged = seat.Staged;
				seat.Staged = null;
				if (!world.Exists(staged))
				{
					return null;
				}
				return staged;
			}
		}
		return null;
	}

	private void Finish(Trip run)
	{
		run.Fallback = true;
		Seat[] seats = run.Seats;
		foreach (Seat seat in seats)
		{
			if (seat != null && world.Exists(seat.Staged))
			{
				return;
			}
		}
		if (trip == run)
		{
			ClearTrip();
		}
	}

	private RoomEntryPose EntryPose(Trip run)
	{
		if (run.Direction != 0)
		{
			return run.Entrance;
		}
		return world.LeaderPose();
	}

	private static Vector3 AtOffset(RoomEntryPose pose, float offset)
	{
		return new Vector3(pose.Position.x + offset, pose.Position.y, pose.Position.z);
	}

	private void Abort(Seat seat)
	{
		if (!seat.Holding)
		{
			return;
		}
		seat.Holding = false;
		if (!seat.Body.Current)
		{
			return;
		}
		try
		{
			world.Retire(seat.Player);
		}
		catch (Exception e)
		{
			world.Error(seat.Player, "retirada", e);
		}
	}

	internal void Cancel()
	{
		Trip trip = this.trip;
		if (trip != null)
		{
			Cancel(trip);
		}
	}

	private void Cancel(Trip run)
	{
		Seat[] seats = run.Seats;
		foreach (Seat seat in seats)
		{
			if (seat != null)
			{
				Abort(seat);
			}
		}
		if (trip == run)
		{
			ClearTrip();
		}
	}

	internal bool BlocksContact(PlayerSlot p, TransitionPoint gate)
	{
		(TransitionPoint, ActorPreparation) tuple = arrivingThrough[p.Index];
		if (!Holds(p))
		{
			if ((object)tuple.Item1 == gate)
			{
				return tuple.Item2.Current;
			}
			return false;
		}
		return true;
	}

	private void ReleaseClearEntrances()
	{
		for (int i = 1; i < arrivingThrough.Length; i++)
		{
			(TransitionPoint, ActorPreparation) tuple = arrivingThrough[i];
			if ((object)tuple.Item1 != null && (!tuple.Item2.Current || !world.InPassage(session.Slots[i], tuple.Item1)))
			{
				arrivingThrough[i] = default;
			}
		}
	}

	internal void Forget(PlayerSlot p)
	{
		arrivingThrough[p.Index] = default;
		Trip trip = this.trip;
		if (trip != null)
		{
			Seat seat = trip.Seats[p.Index];
			if (seat != null)
			{
				trip.Seats[p.Index] = null;
				Discard(seat);
			}
		}
	}

	private void Discard(Seat seat)
	{
		GameObject staged = seat.Staged;
		seat.Staged = null;
		if (!world.Exists(staged))
		{
			return;
		}
		try
		{
			world.Destroy(staged);
		}
		catch (Exception e)
		{
			world.Error(seat.Player, "descarte", e);
		}
	}

	internal void Clear()
	{
		Array.Clear(arrivingThrough, 0, arrivingThrough.Length);
		ClearTrip();
	}

	private void ClearTrip()
	{
		Trip trip = this.trip;
		this.trip = null;
		if (trip == null)
		{
			return;
		}
		Seat[] seats = trip.Seats;
		foreach (Seat seat in seats)
		{
			if (seat != null)
			{
				Discard(seat);
			}
		}
	}
}
