using System;
using System.Collections.Generic;
using InControl;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class SilkRescue : IDisposable
{
	private sealed class Trip
	{
		internal PlayerSlot Player;

		internal ActorHandle Handle;

		internal HeroController Hero;

		internal ActorPreparation Identity;

		internal ActorPreparation TargetIdentity;

		internal PlayerSlot? Target;

		internal ActorHandle TargetHandle;

		internal Vector3 Origin;

		internal Vector3 Position;

		internal Vector3 From;

		internal float Elapsed;

		internal float Arrival;

		internal float Duration;

		internal float NextAttempt;

		internal float LandingOffset;

		internal string Phase = "";

		internal float NextDiagnostic;

		internal bool Transfer;

		internal RescueMotion Motion;

		internal bool Released;

		internal bool Arriving;

		internal bool Simulated;

		internal bool WaitingForGround;

		internal bool Finished;

		internal bool Veiled;

		internal bool SimulationChanged;

		internal RescueVeil? Veil;

		internal PartyProtection.Token? Protection;

		internal RescueVisual? Visual;
	}

	private sealed class Reveal
	{
		internal ActorPreparation Identity;

		internal RescueReveal Visual;

		internal float Elapsed;

		internal float Opacity;
	}

	internal const int SilkCost = 3;

	private readonly LocalSession session;

	private readonly Trip?[] trips = new Trip[8];

	private readonly bool[] starting = new bool[8];

	private readonly Reveal?[] reveals = new Reveal[8];

	private readonly RescueWorld world;

	private readonly string[] lastVisuals = new string[8];

	internal string LastError = "";

	internal SilkRescue(LocalSession session, RescueWorld? world = null)
	{
		this.session = session;
		this.world = world ?? new RescueWorld(session);
	}

	internal bool IsGhost(PlayerSlot p)
	{
		return trips[p.Index] != null;
	}

	internal bool SeekingGround(PlayerSlot p)
	{
		return trips[p.Index]?.WaitingForGround ?? false;
	}

	internal bool TravelReady(PlayerSlot p)
	{
		Trip trip = trips[p.Index];
		if (trip != null && Active(trip) && world.Alive(p) && world.CanReturn(p))
		{
			return !world.NativeOwnsBody(p);
		}
		return false;
	}

	private bool Current(Trip t)
	{
		return t.Identity.Current;
	}

	private bool Active(Trip t)
	{
		if (!t.Finished && Current(t))
		{
			return trips[t.Player.Index] == t;
		}
		return false;
	}

	private bool Pressed(PlayerSlot p)
	{
		return world.Held(p);
	}

	internal bool CanStart(PlayerSlot p)
	{
		if (!starting[p.Index])
		{
			PartyFleaGames fleaGames = session.FleaGames;
			if ((fleaGames == null || !fleaGames.Active) && session.Settings.RescueEnabled.Value)
			{
				PartySequences sequences = session.Sequences;
				if (sequences == null || !sequences.Cinematic)
				{
					return world.CanStart(p);
				}
			}
		}
		return false;
	}

	internal string BindingHint(PlayerSlot p)
	{
		if (p.Index != 0)
		{
			return LocalControls.RescueHint(p.Actions, p.Device);
		}
		InputDevice inputDevice = EquipmentPanelInput.DeviceFor(session, p);
		if (inputDevice != InputDevice.Null && inputDevice.IsAttached)
		{
			return ControllerLabels.Name(InputControlType.RightStickButton, inputDevice.DeviceStyle);
		}
		return session.Settings.RescueKey.Value.ToString();
	}

	internal void Tick()
	{
		PlayerSlot[] slots = session.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			try
			{
				TickReveal(playerSlot);
				Trip trip = trips[playerSlot.Index];
				if (trip != null)
				{
					TickTrip(trip);
					continue;
				}
				bool eligible = CanStart(playerSlot);
				if (playerSlot.Rescue.Tick(playerSlot.Requested && Pressed(playerSlot), eligible, world.HoldDelta, world.Now, session.Settings.RescueHold.Value))
				{
					Begin(playerSlot);
				}
			}
			catch (Exception ex)
			{
				LastError = ex.ToString();
				try
				{
					Cancel(playerSlot, returnToSafety: false);
				}
				catch (Exception ex2)
				{
					LastError = LastError + "\nCleanup: " + ex2;
				}
				session.ReportFlow("rescue", "error=" + LastError, playerSlot.Index + 1);
				session.Status = "Se ha interrumpido el rescate de " + session.Settings.Name(playerSlot.Index) + ". Captura un informe desde F8.";
			}
		}
	}

	internal int? OffscreenWarning(PlayerSlot p)
	{
		if (!session.Settings.OffscreenRecovery.Value)
		{
			return null;
		}
		return p.OffscreenRecovery.WarningSeconds(p.Handle, session.Settings.OffscreenRecoveryDelay.Value);
	}

	internal void TickOffscreen()
	{
		PlayerSlot[] slots;
		if (session.Settings.OffscreenRecovery.Value && session.Count >= 2)
		{
			PartyFleaGames fleaGames = session.FleaGames;
			if (fleaGames == null || !fleaGames.Active)
			{
				if (!CanRecoverOffscreen())
				{
					return;
				}
				GameCameras silentInstance = GameCameras.SilentInstance;
				Camera camera = (silentInstance ? silentInstance.mainCamera : null);
				if (!camera || silentInstance.IsInCinematic || CameraController.IsPositioningCamera)
				{
					return;
				}
				float deltaTime = Time.deltaTime;
				float value = session.Settings.OffscreenRecoveryDelay.Value;
				slots = session.Slots;
				foreach (PlayerSlot playerSlot in slots)
				{
					if (session.IsCurrent(playerSlot) && playerSlot.Requested && playerSlot.Alive && playerSlot.Connected && !playerSlot.Suspended && !IsGhost(playerSlot))
					{
						PartyRoomArrival arrival = session.Arrival;
						if ((arrival == null || !arrival.Holds(playerSlot)) && !InView(camera, world.Position(playerSlot)))
						{
							if (playerSlot.OffscreenRecovery.Tick(playerSlot.Handle, deltaTime, value) && !session.Transports.Has(playerSlot) && world.CanStart(playerSlot))
							{
								try
								{
									ReturnOffscreen(playerSlot, camera);
								}
								catch (Exception ex)
								{
									LastError = ex.ToString();
									session.ReportFlow("rescue", "offscreen return failed: " + ex.GetBaseException().Message, playerSlot.Index + 1);
								}
							}
							continue;
						}
					}
					playerSlot.OffscreenRecovery.Reset();
				}
				return;
			}
		}
		slots = session.Slots;
		for (int i = 0; i < slots.Length; i++)
		{
			slots[i].OffscreenRecovery.Reset();
		}
	}

	private bool CanRecoverOffscreen()
	{
		if (session.GameplayAllowed && !session.Transitions.Pending && !session.Death.Active && !session.Sequences.Cinematic)
		{
			return !session.Transports.Busy;
		}
		return false;
	}

	private static bool InView(Camera camera, Vector3 point, float margin = 0f)
	{
		Vector3 vector = camera.WorldToViewportPoint(point);
		if (vector.z > 0f && vector.x >= margin && vector.x <= 1f - margin && vector.y >= margin)
		{
			return vector.y <= 1f - margin;
		}
		return false;
	}

	private void ReturnOffscreen(PlayerSlot p, Camera camera)
	{
		PlayerSlot[] slots = session.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot == p || !CanAnchorOffscreenReturn(playerSlot, camera) || !session.Landing.OffscreenReturnNear(playerSlot, p, SafeView, out var _))
			{
				continue;
			}
			using (session.Context.Enter(p))
			{
				ActorPreparation identity = new ActorPreparation(session, p);
				ActorPreparation actorPreparation = new ActorPreparation(session, playerSlot);
				world.Prepare(identity);
				if (!identity.Current || !actorPreparation.Current || !CanRecoverOffscreen() || !world.CanStart(p) || InView(camera, world.Position(p)) || !CanAnchorOffscreenReturn(playerSlot, camera) || !session.Landing.OffscreenReturnNear(playerSlot, p, SafeView, out var point2))
				{
					break;
				}
				point2.z = world.Position(p).z;
				if (SafeView(point2))
				{
					world.Position(p, point2);
					world.Restore(p);
					if (identity.Current)
					{
						p.OffscreenRecovery.Reset();
						session.Checkpoints?.Forget(p);
						session.Protection.Grant(p, session.Settings.RecoveryProtection.Value);
						p.SafePoint = point2;
						p.HasSafePoint = true;
						PresentReveal(p);
						session.ReportFlow("rescue", "offscreen return beside P" + (playerSlot.Index + 1), p.Index + 1);
					}
				}
				break;
			}
		}
		bool SafeView(Vector3 point3)
		{
			return InView(camera, point3, 0.025f);
		}
	}

	private bool CanAnchorOffscreenReturn(PlayerSlot p, Camera camera)
	{
		if (session.IsCurrent(p) && p.Requested && p.Alive && p.Connected && !p.Suspended && !p.WaitingForExit && !IsGhost(p))
		{
			PartyRoomArrival arrival = session.Arrival;
			if ((arrival == null || !arrival.Holds(p)) && !session.Transports.Has(p))
			{
				HeroControllerStates cState = p.Hero.cState;
				if (!cState.transitioning && !cState.hazardDeath && !cState.hazardRespawning && !cState.isInCutsceneMovement)
				{
					return InView(camera, world.Position(p));
				}
				return false;
			}
		}
		return false;
	}

	private void Begin(PlayerSlot p)
	{
		if (!CanStart(p))
		{
			return;
		}
		EndReveal(p);
		starting[p.Index] = true;
		try
		{
			ActorPreparation identity = new ActorPreparation(session, p);
			bool flag = false;
			PlayerSlot[] slots = session.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				if (playerSlot != p && world.Near(playerSlot, p, out var _))
				{
					flag = true;
					break;
				}
			}
			if (!identity.Current)
			{
				return;
			}
			if (!flag)
			{
				p.Rescue.Cooldown(world.Now, success: false);
				session.Status = "No hay un compañero con suelo seguro para el rescate. Puedes reintentar en 3 s.";
				return;
			}
			using (session.Context.Enter(p))
			{
				identity.Require();
				world.Prepare(identity);
				identity.Require();
				if (!world.CanStart(p))
				{
					return;
				}
				PartySequences sequences = session.Sequences;
				if (sequences != null && sequences.Cinematic)
				{
					return;
				}
				Vector3 vector = world.Position(p);
				Trip trip = new Trip
				{
					Player = p,
					Identity = identity,
					Handle = p.Handle,
					Hero = p.Hero,
					Origin = vector,
					Position = vector,
					Simulated = world.Simulated(p)
				};
				trips[p.Index] = trip;
				trip.Veil = world.Capture(p);
				identity.Require();
				if (!Active(trip))
				{
					return;
				}
				if (!world.CanPlace(p))
				{
					Finish(trip, completed: false);
					return;
				}
				trip.Protection = session.Protection.Acquire(p);
				trip.Veiled = true;
				trip.Veil.Hide();
				identity.Require();
				if (!Active(trip))
				{
					return;
				}
				if (!world.CanPlace(p))
				{
					Finish(trip, completed: false);
					return;
				}
				world.Freeze(p);
				trip.SimulationChanged = true;
				world.Simulation(p, value: false);
				identity.Require();
				if (!Active(trip))
				{
					return;
				}
				if (!world.CanPlace(p))
				{
					Finish(trip, completed: false);
					return;
				}
				int amount = Math.Min(3, Math.Max(0, p.Data.silk));
				world.SpendSilk(p, amount);
				if (!Active(trip))
				{
					return;
				}
				p.Rescue.Cooldown(world.Now, success: true, session.Settings.RescueCooldown.Value);
				LastError = "";
				Report(trip, "flight", "started silkSpent=" + amount + " silkRemaining=" + p.Data.silk);
				try
				{
					RescueVisual rescueVisual = world.Visual(p, vector);
					if (Active(trip))
					{
						trip.Visual = rescueVisual;
						lastVisuals[p.Index] = rescueVisual?.Source ?? "unavailable";
					}
					else
					{
						rescueVisual?.Dispose();
					}
				}
				catch (Exception ex)
				{
					LastError = "Rescue presentation: " + ex.GetBaseException().Message;
					session.ReportFlow("rescue", "presentation unavailable: " + LastError, p.Index + 1);
				}
			}
		}
		finally
		{
			starting[p.Index] = false;
		}
	}

	private void TickTrip(Trip t)
	{
		PlayerSlot player = t.Player;
		if (!Active(t) || !world.Alive(player))
		{
			Cancel(player, returnToSafety: false);
			return;
		}
		if (!world.CanPlace(player))
		{
			Report(t, "paused", "placement permission unavailable");
			PauseTrip(t);
			return;
		}
		t.Veil?.Hide();
		world.Freeze(player);
		world.Simulation(player, value: false);
		float num = (PartyMath.Finite(world.Delta) ? Mathf.Clamp(world.Delta, 0f, 0.05f) : 0f);
		t.Elapsed += num;
		Vector3 position = t.Position;
		bool arriving = t.Arriving;
		if (!t.Arriving)
		{
			Vector2 vector = world.Steering(player);
			if (!PartyMath.Finite(vector.x) || !PartyMath.Finite(vector.y))
			{
				vector = Vector2.zero;
			}
			vector = Vector2.ClampMagnitude(vector, 1f);
			t.Motion.Step(vector.x, vector.y, session.Settings.RescueSpeed.Value, num, out var dx, out var dy);
			Vector2 delta = new Vector2((float)dx, (float)dy);
			Vector3 vector2 = world.Bound(t.Position, delta);
			Vector3 vector3 = t.Position + Vector3.ClampMagnitude(vector2 - t.Position, delta.magnitude);
			vector3.z = t.Origin.z;
			if (world.Route(player, t.Position, vector3))
			{
				t.Position = vector3;
			}
			else
			{
				Vector3 vector4 = new Vector3(vector3.x, t.Position.y, t.Position.z);
				Vector3 vector5 = new Vector3(t.Position.x, vector3.y, t.Position.z);
				if (world.Route(player, t.Position, vector4))
				{
					t.Position = vector4;
					t.Motion.StopY();
				}
				else if (world.Route(player, t.Position, vector5))
				{
					t.Position = vector5;
					t.Motion.StopX();
				}
				else
				{
					t.Motion.Reset();
				}
			}
			if (Mathf.Abs(t.Position.x - vector3.x) > 0.0001f || Mathf.Abs(vector2.x - vector3.x) > 0.0001f)
			{
				t.Motion.StopX();
			}
			if (Mathf.Abs(t.Position.y - vector3.y) > 0.0001f || Mathf.Abs(vector2.y - vector3.y) > 0.0001f)
			{
				t.Motion.StopY();
			}
			if (!Pressed(player))
			{
				t.Released = true;
			}
			if (t.Elapsed >= 0.1f && (t.Position - t.Origin).sqrMagnitude > 0.1225f)
			{
				ChooseTarget(t, nearbyOnly: true, position, vector);
			}
			if (!t.Arriving && ((t.WaitingForGround && t.Elapsed >= t.NextAttempt) || (!t.WaitingForGround && (t.Elapsed > session.Settings.RescueDuration.Value || (t.Elapsed > 0.25f && t.Released && Pressed(player))))))
			{
				ChooseTarget(t, nearbyOnly: false, position, vector);
			}
		}
		if (t.Arriving)
		{
			if (t.Target == null || !t.TargetIdentity.Current || t.Target.Handle != t.TargetHandle || !world.Near(t.Target, player, out var point, t.LandingOffset) || !t.TargetIdentity.Current || !Active(t) || !world.CanPlace(player))
			{
				WaitForGround(t);
			}
			else
			{
				point.z = t.Origin.z;
				t.LandingOffset = point.x - world.Position(t.Target).x;
				if (t.Transfer)
				{
					Complete(t, point, num);
					return;
				}
				Vector2 vector6 = point - t.Position;
				float magnitude = vector6.magnitude;
				Vector2 vector7 = ((magnitude > 0f) ? (vector6 / magnitude) : Vector2.zero);
				float num2 = (arriving ? num : 0f);
				t.Arrival += num2;
				t.Motion.Step(vector7.x, vector7.y, session.Settings.RescueSpeed.Value, num2, out var dx2, out var dy2, magnitude);
				Vector2 vector8 = new Vector2((float)dx2, (float)dy2);
				bool flag = magnitude <= vector8.magnitude && Vector2.Dot(vector8, vector6) >= 0f;
				Vector3 vector9 = (flag ? point : (t.Position + (Vector3)vector8));
				if (!world.Route(player, t.Position, vector9))
				{
					if (t.Elapsed >= session.Settings.RescueDuration.Value)
					{
						t.Transfer = true;
						Complete(t, point, num);
						return;
					}
					WaitForGround(t);
				}
				else
				{
					if (!Active(t))
					{
						return;
					}
					if (!world.CanPlace(player) || !t.TargetIdentity.Current)
					{
						PauseTrip(t);
						return;
					}
					t.Position = vector9;
					if (flag)
					{
						Complete(t, point, num);
						return;
					}
				}
			}
		}
		if (Active(t))
		{
			if (!world.CanPlace(player))
			{
				PauseTrip(t);
				return;
			}
			world.Position(player, t.Position);
			MoveVisual(t, num, paused: false);
		}
	}

	private void PauseTrip(Trip t)
	{
		t.Motion.Reset();
		t.Position = world.Position(t.Player);
		if (t.Arriving)
		{
			WaitForGround(t);
		}
		MoveVisual(t, 0f, paused: true);
	}

	private void MoveVisual(Trip t, float delta, bool paused)
	{
		RescueVisual visual = t.Visual;
		if (visual == null)
		{
			return;
		}
		try
		{
			visual.Move(t.Position, delta, paused);
		}
		catch (Exception ex)
		{
			if (t.Visual == visual)
			{
				t.Visual = null;
				try
				{
					visual.Dispose();
				}
				catch (Exception ex2)
				{
					ex = new AggregateException(ex, ex2);
				}
			}
			LastError = "Rescue presentation: " + ex;
			session.ReportFlow("rescue", LastError, t.Player.Index + 1);
		}
	}

	private void ChooseTarget(Trip t, bool nearbyOnly, Vector3 previous, Vector2 move)
	{
		PlayerSlot playerSlot = null;
		float num = float.PositiveInfinity;
		float landingOffset = 0f;
		Vector3 to = default;
		ActorPreparation targetIdentity = default;
		PlayerSlot[] slots = session.Slots;
		foreach (PlayerSlot playerSlot2 in slots)
		{
			if (playerSlot2 == t.Player)
			{
				continue;
			}
			ActorPreparation actorPreparation = new ActorPreparation(session, playerSlot2);
			if (!world.Near(playerSlot2, t.Player, out var point) || !actorPreparation.Current || !Active(t))
			{
				continue;
			}
			Vector3 vector = world.Position(playerSlot2);
			Vector2 rhs = vector - t.Position;
			if (!nearbyOnly || (!(rhs.sqrMagnitude > 5.0625f) && (!(Vector2.Dot(move, rhs) <= 0.01f) || !((vector - previous).sqrMagnitude <= (vector - t.Position).sqrMagnitude))))
			{
				point.z = t.Origin.z;
				float sqrMagnitude = ((Vector2)vector - (Vector2)t.Position).sqrMagnitude;
				if (sqrMagnitude < num && ((!nearbyOnly && t.Elapsed >= session.Settings.RescueDuration.Value) || world.Route(t.Player, t.Position, point)) && actorPreparation.Current && Active(t))
				{
					num = sqrMagnitude;
					playerSlot = playerSlot2;
					to = point;
					landingOffset = point.x - vector.x;
					targetIdentity = actorPreparation;
				}
			}
		}
		if (playerSlot == null)
		{
			if (!nearbyOnly)
			{
				WaitForGround(t);
			}
			return;
		}
		t.Target = playerSlot;
		t.TargetIdentity = targetIdentity;
		t.TargetHandle = playerSlot.Handle;
		t.LandingOffset = landingOffset;
		t.From = t.Position;
		t.Duration = (float)PartyMath.ArrivalTime(Math.Sqrt(num));
		t.Arrival = 0f;
		t.Arriving = true;
		t.WaitingForGround = false;
		t.Transfer = !nearbyOnly && t.Elapsed >= session.Settings.RescueDuration.Value && !world.Route(t.Player, t.Position, to);
		Report(t, t.Transfer ? "safe-transfer" : "approach", "target=P" + (playerSlot.Index + 1));
	}

	private void WaitForGround(Trip t)
	{
		Report(t, "seeking", "no current safe destination or approach");
		t.Arriving = false;
		t.WaitingForGround = true;
		t.Target = null;
		t.NextAttempt = t.Elapsed + 0.2f;
	}

	private void Report(Trip t, string phase, string reason)
	{
		if (session.FlowDiagnosticsEnabled && (!(t.Phase == phase) || !(world.Now < t.NextDiagnostic)))
		{
			t.Phase = phase;
			t.NextDiagnostic = world.Now + 2f;
			LocalSession localSession = session;
			string[] array = new string[16]
			{
				"phase=",
				phase,
				" reason=",
				reason,
				" elapsed=",
				t.Elapsed.ToString(),
				" position=",
				null,
				null,
				null,
				null,
				null,
				null,
				null,
				null,
				null
			};
			Vector3 position = t.Position;
			array[7] = position.ToString();
			array[8] = " target=";
			PlayerSlot? target = t.Target;
			array[9] = ((target != null) ? new int?(target.Index + 1) : ((int?)null)).ToString();
			array[10] = " generation=";
			array[11] = t.Handle.Generation.ToString();
			array[12] = " velocity=";
			array[13] = t.Motion.X.ToString();
			array[14] = ",";
			array[15] = t.Motion.Y.ToString();
			localSession.ReportFlow("rescue", string.Concat(array), t.Player.Index + 1);
		}
	}

	private void Complete(Trip t, Vector3 goal, float delta)
	{
		PlayerSlot player = t.Player;
		using (session.Context.Enter(player))
		{
			if (!Active(t) || t.Target == null || !t.TargetIdentity.Current || !world.CanPlace(player) || !world.Near(t.Target, player, out var point, t.LandingOffset) || !Active(t) || !t.TargetIdentity.Current || !world.CanPlace(player))
			{
				return;
			}
			point.z = t.Origin.z;
			if (!t.Transfer && (point - goal).sqrMagnitude > 0.0001f)
			{
				WaitForGround(t);
				return;
			}
			world.Position(player, point);
			t.Position = point;
			bool completed = false;
			try
			{
				world.Restore(player);
				completed = true;
				if (!Active(t))
				{
					return;
				}
				session.Checkpoints?.Forget(player);
				session.Protection.Grant(player, session.Settings.RecoveryProtection.Value);
				player.SafePoint = point;
				player.HasSafePoint = true;
				Report(t, "completed", t.Transfer ? "validated endpoint transfer" : "bounded approach");
				MoveVisual(t, delta, paused: false);
				if (!Active(t))
				{
					return;
				}
				try
				{
					t.Visual?.Arrived(point);
				}
				catch (Exception ex)
				{
					session.Trace?.Record("rescue", "arrival cloth sound: " + ex.GetBaseException().Message, player.Index + 1);
				}
			}
			finally
			{
				Finish(t, completed);
			}
		}
	}

	private void Finish(Trip t, bool completed)
	{
		if (t.Finished)
		{
			return;
		}
		t.Finished = true;
		PlayerSlot player = t.Player;
		if (trips[player.Index] == t)
		{
			trips[player.Index] = null;
		}
		try
		{
			if (Current(t) && t.Veiled)
			{
				t.Veil?.Restore();
			}
		}
		finally
		{
			try
			{
				if (Current(t) && !completed && t.SimulationChanged && !world.NativeOwnsBody(player))
				{
					world.Simulation(player, t.Simulated);
				}
			}
			finally
			{
				try
				{
					t.Protection?.Dispose();
				}
				finally
				{
					t.Protection = null;
					try
					{
						t.Visual?.Dispose();
					}
					finally
					{
						t.Visual = null;
						if (Current(t))
						{
							if ((t.Veiled || t.SimulationChanged) | completed)
							{
								world.ClearInput(player);
							}
							if (Current(t))
							{
								if ((session.Context.Current ?? session.Primary) == player && session.NativeStateCurrent)
								{
									session.Input.ForceDreamNailRePress = true;
								}
								player.ForceDreamRepress = true;
								player.Rescue.Reset(requireRelease: true);
							}
						}
					}
				}
			}
		}
		if (completed && Current(t))
		{
			PresentReveal(player);
		}
	}

	internal void PresentReveal(PlayerSlot p)
	{
		try
		{
			if (!world.Alive(p) || !world.CanPlace(p))
			{
				return;
			}
			EndReveal(p);
			ActorPreparation identity = new ActorPreparation(session, p);
			RescueReveal rescueReveal = world.Reveal(p);
			if (rescueReveal != null)
			{
				if (identity.Current && world.Alive(p) && world.CanPlace(p))
				{
					reveals[p.Index] = new Reveal
					{
						Identity = identity,
						Visual = rescueReveal
					};
					rescueReveal.Show(0f);
				}
				else
				{
					rescueReveal.Dispose();
				}
			}
		}
		catch (Exception ex)
		{
			LastError = "Silk appearance: " + ex.GetBaseException().Message;
			EndReveal(p);
		}
	}

	private void TickReveal(PlayerSlot p)
	{
		Reveal reveal = reveals[p.Index];
		if (reveal == null)
		{
			return;
		}
		if (!reveal.Identity.Current || !world.Alive(p) || !world.CanPlace(p))
		{
			EndReveal(p);
			return;
		}
		float num = (PartyMath.Finite(world.Delta) ? Mathf.Clamp(world.Delta, 0f, 0.05f) : 0f);
		reveal.Elapsed += num;
		reveal.Opacity = (float)RescueMotion.Opacity(reveal.Elapsed);
		if ((double)reveal.Elapsed >= 0.4)
		{
			EndReveal(p);
		}
		else
		{
			reveal.Visual.Show(reveal.Opacity);
		}
	}

	private void EndReveal(PlayerSlot p)
	{
		Reveal? obj = reveals[p.Index];
		reveals[p.Index] = null;
		obj?.Visual.Dispose();
	}

	internal void Cancel(PlayerSlot p, bool returnToSafety = true)
	{
		p.OffscreenRecovery.Reset();
		EndReveal(p);
		Trip trip = trips[p.Index];
		if (trip == null)
		{
			return;
		}
		if (returnToSafety && Current(trip) && world.Alive(p))
		{
			if (!world.CanReturn(p))
			{
				session.Status = "El rescate esperará a que termine la secuencia para volver.";
				return;
			}
			Vector3 point = trip.Origin;
			bool flag = world.Supported(point, p);
			if (!flag && p.HasSafePoint && world.Supported(p.SafePoint, p))
			{
				point = p.SafePoint;
				flag = true;
			}
			if (!flag)
			{
				PlayerSlot[] slots = session.Slots;
				foreach (PlayerSlot playerSlot in slots)
				{
					if (playerSlot != p && world.Near(playerSlot, p, out point))
					{
						flag = true;
						break;
					}
				}
			}
			if (flag)
			{
				using (session.Context.Enter(p))
				{
					if (!Active(trip) || !world.CanReturn(p))
					{
						return;
					}
					world.Position(p, point);
					bool completed = false;
					try
					{
						world.Restore(p);
						completed = true;
						if (Active(trip))
						{
							session.Protection.Grant(p, session.Settings.RecoveryProtection.Value);
						}
						return;
					}
					finally
					{
						Finish(trip, completed);
					}
				}
			}
			WaitForGround(trip);
			session.Status = "Esperando suelo seguro para devolver a " + session.Settings.Name(p.Index) + ".";
		}
		else
		{
			Finish(trip, completed: false);
		}
	}

	internal void CancelAll(bool returnToSafety = true)
	{
		List<Exception> list = null;
		PlayerSlot[] slots = session.Slots;
		foreach (PlayerSlot p in slots)
		{
			try
			{
				Cancel(p, returnToSafety);
			}
			catch (Exception item)
			{
				(list ?? (list = new List<Exception>())).Add(item);
			}
		}
		if (list != null)
		{
			throw new AggregateException("Party rescue cleanup", list);
		}
	}

	internal object Snapshot()
	{
		object[] array = new object[8];
		for (int i = 0; i < 8; i++)
		{
			Trip trip = trips[i];
			array[i] = new
			{
				player = i + 1,
				phase = trip?.Phase,
				transfer = trip?.Transfer,
				elapsed = trip?.Elapsed,
				active = (trip != null),
				arriving = trip?.Arriving,
				seekingGround = trip?.WaitingForGround,
				target = ((trip != null) ? (trip.Target?.Index + 1) : ((int?)null)),
				visual = (trip?.Visual?.Source ?? lastVisuals[i]),
				velocity = ((trip == null) ? null : new
				{
					x = trip.Motion.X,
					y = trip.Motion.Y
				}),
				revealing = (reveals[i] != null),
				opacity = reveals[i]?.Opacity
			};
		}
		return new
		{
			players = array,
			error = LastError
		};
	}

	public void Dispose()
	{
		CancelAll(returnToSafety: false);
	}
}
