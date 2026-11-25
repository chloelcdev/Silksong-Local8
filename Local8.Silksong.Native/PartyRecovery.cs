using System;
using System.Collections.Generic;
using GlobalEnums;
using Local8.Silksong.Core;
using Local8.Silksong.Diagnostics;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyRecovery
{
	private sealed class BlinkState
	{
		internal ActorPreparation Identity;

		internal RecoveryBlink Visual;

		internal double Elapsed;

		internal double Duration;
	}

	private sealed class Entry
	{
		internal PlayerSlot Player;

		internal ActorPreparation Identity;

		internal ActorPreparation RestartIdentity;

		internal RecoveryBody? Body;

		internal PartyProtection.Token? Protection;

		internal bool Hazard;

		internal double SearchElapsed;

		internal ActorPreparation BenchIdentity;

		internal PlayerSlot? Bench;

		internal int Donated;

		internal double ReviveRetry;

		internal Vector3 LandingPoint;

		internal string LandingSource = "not selected";

		internal int Stepping;

		internal bool Ending;

		internal bool Releasing;

		internal bool Completed;

		internal bool Leaving;

		internal bool Restart;

		internal bool RestartHazard;
	}

	private readonly struct Step : IDisposable
	{
		private readonly PartyRecovery owner;

		private readonly Entry entry;

		internal Step(PartyRecovery owner, Entry entry)
		{
			this.owner = owner;
			this.entry = entry;
			entry.Stepping++;
		}

		public void Dispose()
		{
			if (--entry.Stepping == 0 && entry.Ending)
			{
				owner.Release(entry);
			}
		}
	}

	private sealed class NativeBackend : RecoveryBackend
	{
		private sealed class Hidden : RecoveryBody
		{
			private readonly LocalSession s;

			private readonly PlayerSlot p;

			private readonly ActorVeil veil;

			private readonly bool simulated;

			internal Hidden(LocalSession s, PlayerSlot p)
			{
				this.s = s;
				this.p = p;
				simulated = p.Simulation.Desired(p.Hero.Body.simulated);
				veil = new ActorVeil(p.Hero.gameObject);
			}

			internal override void Hold()
			{
				veil.Hide();
				p.Hero.Body.linearVelocity = Vector2.zero;
				s.SetSimulation(p, value: false);
			}

			internal override void Release(bool completed)
			{
				try
				{
					veil.Restore();
				}
				finally
				{
					if (!completed)
					{
						s.SetSimulation(p, simulated);
					}
				}
			}
		}

		private readonly LocalSession s;

		private readonly RecoveryLanding landing;

		private static readonly Action<HeroController> ResetRegen = FieldAccess.OpenMethod<Action<HeroController>>(typeof(HeroController), "ResetSilkRegen", Array.Empty<Type>());

		internal NativeBackend(LocalSession s)
		{
			this.s = s;
			landing = new RecoveryLanding(s);
		}

		internal override bool Available(PlayerSlot p)
		{
			return p.Hero;
		}

		internal override RecoveryBody Prepare(PlayerSlot p)
		{
			ActorPreparation actorPreparation = new ActorPreparation(s, p);
			actorPreparation.StopCoroutines();
			actorPreparation.CancelActions();
			ResetRegen(p.Hero);
			actorPreparation.Require();
			s.Platforms?.Detach(p);
			actorPreparation.Require();
			s.Benches.Retire(p);
			actorPreparation.Require();
			p.Actions.ClearInputState();
			actorPreparation.Require();
			Array.Clear(p.Queue, 0, p.Queue.Length);
			p.Hero.ResetVelocity();
			actorPreparation.Require();
			return new Hidden(s, p);
		}

		internal override bool Advancing(PlayerSlot p)
		{
			PartyDeath death = s.Death;
			if ((death == null || !death.Active) && s.GameplayAllowed && p.Connected && !p.Suspended && !p.Hero.IsBlocked(HeroLockStates.ControlLocked))
			{
				return !p.Hero.IsBlocked(HeroLockStates.GravityLocked);
			}
			return false;
		}

		internal override bool Landing(PlayerSlot p, bool hazard, out Vector3 point)
		{
			return landing.Try(p, hazard, out point);
		}

		internal override bool BenchLanding(PlayerSlot bench, PlayerSlot actor, out Vector3 point)
		{
			for (int i = 0; i < 12; i++)
			{
				int num = (i + actor.Index) % 12;
				float offset = (float)(num / 2 + 1) * 1.2f * (float)((num % 2 == 0) ? 1 : (-1));
				if (s.Landing.BenchPoint(bench, actor, offset, out point) && s.Landing.Supported(point, actor))
				{
					return true;
				}
			}
			point = default;
			return false;
		}

		internal override void Reveal(PlayerSlot p)
		{
			s.Rescue.PresentReveal(p);
		}

		internal override bool EmergencyLanding(PlayerSlot p, out Vector3 point)
		{
			return landing.Emergency(p, out point);
		}

		internal override RecoveryBlink? Blink(PlayerSlot p)
		{
			return NativeRecoveryBlink.Create(s, p);
		}

		internal override bool BlinkAllowed(PlayerSlot p)
		{
			if (p.Alive && !p.Hero.cState.hazardDeath && !p.Hero.cState.hazardRespawning && !p.Hero.cState.transitioning && !p.Hero.cState.isInCutsceneMovement && !p.Hero.controlReqlinquished)
			{
				PartySequences sequences = s.Sequences;
				if (sequences == null || !sequences.Cinematic)
				{
					PartyTransports transports = s.Transports;
					if (transports == null || !transports.Busy)
					{
						return !s.Rescue.IsGhost(p);
					}
				}
			}
			return false;
		}

		internal override string LandingSource(PlayerSlot p)
		{
			return landing.Source(p);
		}

		internal override void Restore(PlayerSlot p, Vector3 point, bool hazard)
		{
			ActorPreparation actorPreparation = new ActorPreparation(s, p);
			actorPreparation.Require();
			if (hazard)
			{
				if (RecoveryLanding.Facing(p.Data.hazardRespawnFacing, p.Hero.transform.position.x, point.x, p.Hero.cState.facingRight))
				{
					p.Hero.FaceRight();
				}
				else
				{
					p.Hero.FaceLeft();
				}
				actorPreparation.Require();
			}
			p.Hero.transform.position = point;
			p.Data.health = (hazard ? Math.Max(1, p.Data.health) : p.Data.CurrentMaxHealth);
			s.RestoreActor(p, preserveDamage: false, hazard);
		}

		internal override void LeavingScene(PlayerSlot p, bool hazard)
		{
			p.Data.health = (hazard ? Math.Max(1, p.Data.health) : p.Data.CurrentMaxHealth);
			p.Data.disablePause = false;
		}
	}

	private readonly LocalSession s;

	private readonly RecoveryBackend backend;

	private readonly Entry?[] entries = new Entry[8];

	private readonly bool[] restarting = new bool[8];

	private bool ticking;

	private int clearing;

	internal const double HazardSearchLimit = 2.0;

	private readonly BlinkState?[] blinks = new BlinkState[8];

	internal string LastError = "";

	internal bool Manual
	{
		get
		{
			LocalSettings settings = s.Settings;
			if (settings != null && settings.ManualRevival.Value)
			{
				return s.Death?.Enabled ?? true;
			}
			return false;
		}
	}

	internal PartyRecovery(LocalSession session)
		: this(session, new NativeBackend(session))
	{
	}

	internal PartyRecovery(LocalSession session, RecoveryBackend backend)
	{
		s = session;
		this.backend = backend;
	}

	internal bool Active(PlayerSlot p)
	{
		Entry entry = entries[p.Index];
		if (entry != null && !entry.Ending)
		{
			return Current(entry);
		}
		return false;
	}

	internal bool TravelReady(PlayerSlot p)
	{
		if (Active(p) && backend.Available(p))
		{
			return backend.Advancing(p);
		}
		return false;
	}

	internal bool Fatal(PlayerSlot p)
	{
		Entry entry = entries[p.Index];
		if (entry != null && !entry.Ending && Current(entry) && !entry.Hazard && p.Down)
		{
			return p.Data.health <= 0;
		}
		return false;
	}

	internal bool WaitingForRevival(PlayerSlot p)
	{
		if (Manual && Fatal(p))
		{
			Entry entry = entries[p.Index];
			if (entry != null && entry.Donated == 0)
			{
				return entry.Bench == null;
			}
		}
		return false;
	}

	internal int DonationRoom(PlayerSlot p)
	{
		return Math.Max(0, p.Data.CurrentMaxHealth - (entries[p.Index]?.Donated ?? 0));
	}

	internal void RestAtBench(PlayerSlot donor)
	{
		if (!Manual || !donor.Data.atBench || !s.IsCurrent(donor) || !donor.Connected || donor.Suspended || donor.Down || donor.Data.health <= 0)
		{
			return;
		}
		PartyDeath death = s.Death;
		if (death != null && death.Active)
		{
			return;
		}
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (Fatal(playerSlot))
			{
				Entry entry = entries[playerSlot.Index];
				if (entry != null && (entry.Bench == null || !entry.BenchIdentity.Current || !entry.Bench.Data.atBench))
				{
					entry.Bench = donor;
					entry.BenchIdentity = new ActorPreparation(s, donor);
				}
			}
		}
	}

	internal void CaptureKnockouts()
	{
		if (!Manual)
		{
			return;
		}
		PartyDeath death = s.Death;
		if (death != null && death.Active)
		{
			return;
		}
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (Fatal(playerSlot))
			{
				Entry entry = entries[playerSlot.Index];
				if (entry != null)
				{
					playerSlot.CarriedKnockout = entry.Donated;
				}
			}
		}
	}

	internal void RestoreCarriedKnockout(PlayerSlot p)
	{
		if (p.CarriedKnockout >= 0 && p.Ready && s.IsCurrent(p))
		{
			int carriedKnockout = p.CarriedKnockout;
			p.CarriedKnockout = -1;
			p.Data.health = 0;
			Begin(p, hazard: false);
			Entry entry = entries[p.Index];
			if (entry != null)
			{
				entry.Donated = carriedKnockout;
			}
		}
	}

	private bool Current(Entry e)
	{
		return e.Identity.Current;
	}

	private bool Continue(Entry e)
	{
		if (!e.Ending && entries[e.Player.Index] == e && Current(e))
		{
			return true;
		}
		Finish(e, completed: false);
		return false;
	}

	private void Restart(Entry e, PlayerSlot p, bool hazard)
	{
		e.Restart = true;
		e.RestartHazard = hazard;
		e.RestartIdentity = new ActorPreparation(s, p);
	}

	internal void Begin(PlayerSlot p, bool hazard)
	{
		if (clearing > 0 || !p.Requested || !p.Ready || !s.IsCurrent(p) || !backend.Available(p))
		{
			return;
		}
		Entry entry = entries[p.Index];
		if (entry != null && Current(entry))
		{
			if (entry.Ending)
			{
				Restart(entry, p, hazard);
			}
			return;
		}
		Cancel(p);
		if (!p.Requested || !p.Ready || !s.IsCurrent(p))
		{
			return;
		}
		Entry entry2 = entries[p.Index];
		if (entry2 != null)
		{
			if (entry2.Ending)
			{
				Restart(entry2, p, hazard);
			}
			return;
		}
		Entry entry3 = new Entry
		{
			Player = p,
			Identity = new ActorPreparation(s, p),
			Hazard = hazard
		};
		entries[p.Index] = entry3;
		try
		{
			using (new Step(this, entry3))
			{
				p.Down = true;
				p.Recovery.Start((!hazard) ? ((double)(s.Settings?.DeathRecovery.Value ?? 20f)) : (((double?)s.Settings?.HazardRecovery.Value) ?? 0.75));
				using (s.Context.Enter(p))
				{
					s.Rescue.Cancel(p, returnToSafety: false);
					if (!Continue(entry3))
					{
						return;
					}
					s.Transitions.Cancel(p);
					if (!Continue(entry3))
					{
						return;
					}
					s.Transports?.Retire(p);
					if (!Continue(entry3))
					{
						return;
					}
					s.Protection.Clear(p);
					if (!Continue(entry3))
					{
						return;
					}
					entry3.Body = backend.Prepare(p);
					if (!Continue(entry3))
					{
						return;
					}
					entry3.Protection = s.Protection.Acquire(p);
					if (Continue(entry3))
					{
						entry3.Body.Hold();
						if (Continue(entry3))
						{
							LastError = "";
							s.Trace?.Record("recovery", hazard ? "hazard started" : "knockout started", p.Index + 1);
							LocalSession localSession = s;
							string[] array = new string[5]
							{
								hazard ? "hazard" : "knockout",
								" started; native marker=",
								null,
								null,
								null
							};
							Vector3 hazardRespawnLocation = p.Data.hazardRespawnLocation;
							array[2] = hazardRespawnLocation.ToString();
							array[3] = "; ";
							array[4] = s.Checkpoints?.Describe(p);
							localSession.ReportFlow("recovery", string.Concat(array), p.Index + 1);
						}
					}
				}
			}
		}
		catch (Exception error)
		{
			Fail(entry3, error);
		}
	}

	internal void Tick()
	{
		Tick(Time.deltaTime);
	}

	internal void Tick(float delta)
	{
		if (ticking)
		{
			return;
		}
		ticking = true;
		try
		{
			TickBlinks(delta);
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				Entry entry = entries[playerSlot.Index];
				if (entry == null || entry.Ending || entry.Stepping > 0)
				{
					continue;
				}
				try
				{
					using (new Step(this, entry))
					{
						int num;
						if (!Current(entry) || !backend.Available(playerSlot) || !playerSlot.Requested)
						{
							Finish(entry, completed: false);
						}
						else
						{
							if (!Continue(entry))
							{
								continue;
							}
							entry.Body?.Hold();
							if (!Continue(entry))
							{
								continue;
							}
							PartyTransports transports = s.Transports;
							if (transports == null || !transports.Busy)
							{
								PartySequences sequences = s.Sequences;
								if (sequences == null || !sequences.Cinematic)
								{
									num = (backend.Advancing(playerSlot) ? 1 : 0);
									goto IL_0103;
								}
							}
							num = 0;
							goto IL_0103;
						}
						goto end_IL_0063;
						IL_014d:
						bool flag;
						if (flag && playerSlot.Recovery.Seeking && PartyMath.Finite(delta) && delta > 0f)
						{
							entry.SearchElapsed += Math.Min(0.1, delta);
						}
						if (!playerSlot.Recovery.Tick(delta, flag))
						{
							continue;
						}
						bool flag2 = backend.Landing(playerSlot, entry.Hazard, out var point);
						if (Continue(entry))
						{
							if (flag2 || !entry.Hazard || !(entry.SearchElapsed + 1E-06 >= 2.0))
							{
								goto IL_020b;
							}
							flag2 = backend.EmergencyLanding(playerSlot, out point);
							if (Continue(entry))
							{
								goto IL_020b;
							}
						}
						goto end_IL_0063;
						IL_0103:
						flag = (byte)num != 0;
						if (Continue(entry))
						{
							if (entry.Hazard || (!Manual && entry.Donated <= 0))
							{
								goto IL_014d;
							}
							if (flag)
							{
								TryAuthorizedRevival(entry, delta);
							}
							if (!Manual && !entry.Ending)
							{
								goto IL_014d;
							}
						}
						goto end_IL_0063;
						IL_020b:
						if (!flag2)
						{
							continue;
						}
						entry.LandingPoint = point;
						entry.LandingSource = backend.LandingSource(playerSlot);
						if (!Continue(entry))
						{
							continue;
						}
						using (s.Context.Enter(playerSlot))
						{
							backend.Restore(playerSlot, point, entry.Hazard);
							if (!Continue(entry))
							{
								continue;
							}
							if (!entry.Hazard)
							{
								s.Checkpoints?.Forget(playerSlot);
							}
							playerSlot.SafePoint = point;
							playerSlot.HasSafePoint = true;
							s.Protection.Grant(playerSlot, s.Settings?.RecoveryProtection.Value ?? 1f);
							if (Continue(entry))
							{
								Finish(entry, completed: true);
								GameplayTrace? trace = s.Trace;
								Vector3 vector;
								if (trace != null)
								{
									string[] array = new string[9]
									{
										entry.Hazard ? "hazard" : "knockout",
										" restored via ",
										entry.LandingSource,
										" at ",
										null,
										null,
										null,
										null,
										null
									};
									vector = point;
									array[4] = vector.ToString();
									array[5] = "; native marker=";
									vector = playerSlot.Data.hazardRespawnLocation;
									array[6] = vector.ToString();
									array[7] = " facing=";
									array[8] = playerSlot.Data.hazardRespawnFacing.ToString();
									trace.Record("recovery", string.Concat(array), playerSlot.Index + 1);
								}
								LocalSession localSession = s;
								string[] array2 = new string[8] { "restored via ", entry.LandingSource, " at ", null, null, null, null, null };
								vector = point;
								array2[3] = vector.ToString();
								array2[4] = "; search=";
								array2[5] = entry.SearchElapsed.ToString();
								array2[6] = "; ";
								array2[7] = s.Checkpoints?.Describe(playerSlot);
								localSession.ReportFlow("recovery", string.Concat(array2), playerSlot.Index + 1);
							}
						}
						end_IL_0063:;
					}
				}
				catch (Exception error)
				{
					Fail(entry, error);
				}
			}
		}
		finally
		{
			ticking = false;
		}
	}

	private void TryAuthorizedRevival(Entry e, float delta)
	{
		PartyDeath death = s.Death;
		if ((death != null && death.Active) || !PartyMath.Finite(delta) || delta <= 0f)
		{
			return;
		}
		PlayerSlot playerSlot = e.Bench;
		if (playerSlot != null && (!e.BenchIdentity.Current || !playerSlot.Ready || !playerSlot.Data.atBench || !playerSlot.Connected || playerSlot.Down || playerSlot.WaitingForExit))
		{
			playerSlot = (e.Bench = null);
		}
		if (playerSlot == null && e.Donated == 0)
		{
			return;
		}
		e.ReviveRetry -= Math.Min(0.1, delta);
		if (!(e.ReviveRetry > 1E-06))
		{
			e.ReviveRetry = 0.2;
			if ((playerSlot == null || !RestoreDonation(e, e.Player.Data.CurrentMaxHealth, playerSlot)) && e.Donated > 0)
			{
				RestoreDonation(e, e.Donated, null);
			}
		}
	}

	internal bool Revive(PlayerSlot p, int masks)
	{
		if (masks > 0 && Fatal(p))
		{
			PartyDeath death = s.Death;
			if ((death == null || !death.Active) && p.Connected && !p.Suspended)
			{
				PartyTransports transports = s.Transports;
				if (transports == null || !transports.Busy)
				{
					PartySequences sequences = s.Sequences;
					if (sequences == null || !sequences.Cinematic)
					{
						Entry entry = entries[p.Index];
						if (entry.Stepping > 0)
						{
							return false;
						}
						if (Manual)
						{
							int num = Math.Min(masks, DonationRoom(p));
							if (num <= 0)
							{
								return false;
							}
							entry.Donated += num;
							entry.ReviveRetry = 0.0;
							return true;
						}
						try
						{
							using (new Step(this, entry))
							{
								return RestoreDonation(entry, masks, null);
							}
						}
						catch (Exception error)
						{
							Fail(entry, error);
							return false;
						}
					}
				}
			}
		}
		return false;
	}

	private bool RestoreDonation(Entry e, int masks, PlayerSlot? bench)
	{
		PlayerSlot player = e.Player;
		if (!backend.Available(player) || !Continue(e))
		{
			return false;
		}
		bool flag = ((bench == null) ? backend.Landing(player, hazard: false, out var point) : backend.BenchLanding(bench, player, out point));
		if (!Continue(e) || !flag || (bench != null && (!e.BenchIdentity.Current || !bench.Data.atBench)))
		{
			return false;
		}
		using (s.Context.Enter(player))
		{
			backend.Restore(player, point, hazard: false);
			if (!Continue(e))
			{
				return false;
			}
			s.Checkpoints?.Forget(player);
			player.Data.health = Math.Min(masks, player.Data.CurrentMaxHealth);
			player.SafePoint = point;
			player.HasSafePoint = true;
			s.Protection.Grant(player, s.Settings?.RecoveryProtection.Value ?? 1f);
			if (!Continue(e))
			{
				return false;
			}
			Finish(e, completed: true);
			s.Trace?.Record("revive", ((bench == null) ? "bind donation: " : "bench rest: ") + player.Data.health + " masks", player.Index + 1);
			return true;
		}
	}

	private void Fail(Entry e, Exception error)
	{
		LastError = error.ToString();
		e.Restart = false;
		try
		{
			Finish(e, completed: false);
		}
		catch (Exception ex)
		{
			LastError = LastError + "\nCleanup: " + ex;
		}
		PlayerSlot player = e.Player;
		if (Current(e))
		{
			Entry entry = entries[player.Index];
			if (entry == null || entry == e)
			{
				player.Error = "No se pudo recuperar esta Hornet: " + error.GetBaseException().Message;
				s.Status = s.Settings.Name(player.Index) + ": revisa la plaza y captura el informe desde F8.";
			}
		}
	}

	private void Finish(Entry e, bool completed)
	{
		if (!e.Ending)
		{
			e.Ending = true;
			e.Completed = completed;
			if (e.Stepping == 0)
			{
				Release(e);
			}
		}
	}

	private void Release(Entry e)
	{
		if (e.Releasing)
		{
			return;
		}
		e.Releasing = true;
		PlayerSlot player = e.Player;
		bool flag = false;
		try
		{
			using (Current(e) ? s.Context.Enter(player) : default(NativeContext.Lease))
			{
				try
				{
					if (Current(e) && e.Leaving)
					{
						backend.LeavingScene(player, e.Hazard);
					}
				}
				finally
				{
					try
					{
						if (Current(e))
						{
							e.Body?.Release(e.Completed);
						}
					}
					finally
					{
						e.Body = null;
						PartyProtection.Token protection = e.Protection;
						e.Protection = null;
						try
						{
							protection?.Dispose();
						}
						finally
						{
							if (Current(e) && entries[player.Index] == e)
							{
								player.Down = false;
								player.Recovery.Reset();
								player.Actions.ClearInputState();
								Array.Clear(player.Queue, 0, player.Queue.Length);
								player.ForceDreamRepress = true;
							}
						}
					}
				}
				flag = true;
			}
		}
		finally
		{
			bool flag2 = flag && e.Restart && e.RestartIdentity.Current && entries[player.Index] == e;
			e.Restart = false;
			if (entries[player.Index] == e)
			{
				entries[player.Index] = null;
			}
			if (flag && e.Completed && !e.Leaving && !flag2 && clearing == 0 && Current(e) && !player.Down && entries[player.Index] == null)
			{
				if (e.Hazard)
				{
					StartBlink(player);
				}
				else
				{
					backend.Reveal(player);
				}
			}
			if (flag2)
			{
				if (restarting[player.Index])
				{
					Fail(e, new InvalidOperationException("La recuperación se canceló repetidamente durante su limpieza."));
				}
				else
				{
					restarting[player.Index] = true;
					try
					{
						Begin(player, e.RestartHazard);
					}
					finally
					{
						restarting[player.Index] = false;
					}
				}
			}
		}
	}

	private void StartBlink(PlayerSlot p)
	{
		StopBlink(p);
		ActorPreparation identity = new ActorPreparation(s, p);
		RecoveryBlink recoveryBlink = null;
		try
		{
			using (s.Context.Enter(p))
			{
				recoveryBlink = backend.Blink(p);
				if (recoveryBlink != null && identity.Current && p.Requested && p.Ready && !p.Down && entries[p.Index] == null && clearing <= 0)
				{
					double num = s.Settings?.RecoveryProtection.Value ?? 1f;
					if (PartyMath.Finite(num) && !(num <= 0.0))
					{
						BlinkState blinkState = new BlinkState
						{
							Identity = identity,
							Visual = recoveryBlink,
							Duration = num
						};
						blinks[p.Index] = blinkState;
						recoveryBlink = null;
						blinkState.Visual.Show(HazardBlink.Opacity(0.0, num));
					}
				}
			}
		}
		catch (Exception ex)
		{
			LastError = "Hazard blink: " + ex;
			s.Trace?.Record("recovery", "hazard blink unavailable: " + ex.GetBaseException().Message, p.Index + 1);
			StopBlink(p);
		}
		finally
		{
			recoveryBlink?.Dispose();
		}
	}

	private void TickBlinks(float delta)
	{
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			BlinkState blinkState = blinks[playerSlot.Index];
			if (blinkState == null)
			{
				continue;
			}
			try
			{
				if (!blinkState.Identity.Current || !blinkState.Visual.Current || !playerSlot.Requested || !playerSlot.Ready || playerSlot.Down || !playerSlot.Connected || playerSlot.Suspended || playerSlot.WaitingForExit || !backend.BlinkAllowed(playerSlot))
				{
					StopBlink(playerSlot);
				}
				else
				{
					if (!backend.Advancing(playerSlot) || !PartyMath.Finite(delta) || delta <= 0f || blinks[playerSlot.Index] != blinkState || !blinkState.Identity.Current)
					{
						continue;
					}
					blinkState.Elapsed += Math.Min(0.1, delta);
					if (blinkState.Elapsed + 1E-06 >= blinkState.Duration)
					{
						StopBlink(playerSlot);
						continue;
					}
					using (s.Context.Enter(playerSlot))
					{
						blinkState.Visual.Show(HazardBlink.Opacity(blinkState.Elapsed, blinkState.Duration));
					}
					continue;
				}
			}
			catch (Exception ex)
			{
				LastError = "Hazard blink: " + ex;
				StopBlink(playerSlot);
			}
		}
	}

	private void StopBlink(PlayerSlot p)
	{
		BlinkState blinkState = blinks[p.Index];
		blinks[p.Index] = null;
		try
		{
			blinkState?.Visual.Dispose();
		}
		catch (Exception ex)
		{
			LastError = "Hazard blink cleanup: " + ex;
			s.Trace?.Record("recovery", "hazard blink cleanup failed: " + ex.GetBaseException().Message, p.Index + 1);
		}
	}

	internal void Cancel(PlayerSlot p)
	{
		StopBlink(p);
		Entry entry = entries[p.Index];
		if (entry != null)
		{
			entry.Restart = false;
			Finish(entry, completed: false);
		}
	}

	internal void LeavingScene(PlayerSlot p)
	{
		StopBlink(p);
		Entry entry = entries[p.Index];
		if (entry != null && Current(entry))
		{
			entry.Restart = false;
			entry.Leaving = true;
			Finish(entry, completed: false);
		}
	}

	internal void CancelAll()
	{
		List<Exception> list = null;
		clearing++;
		try
		{
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot p in slots)
			{
				try
				{
					Cancel(p);
				}
				catch (Exception item)
				{
					(list ?? (list = new List<Exception>())).Add(item);
				}
			}
		}
		finally
		{
			clearing--;
		}
		if (list != null)
		{
			throw new AggregateException("Party recovery cleanup", list);
		}
	}

	internal object Snapshot()
	{
		object[] array = new object[8];
		for (int i = 0; i < 8; i++)
		{
			Entry entry = entries[i];
			RecoveryClock recovery = s.Slots[i].Recovery;
			array[i] = new
			{
				player = i + 1,
				active = (entry != null),
				hazard = entry?.Hazard,
				remaining = recovery.Remaining,
				seekingGround = recovery.Seeking,
				searchElapsed = entry?.SearchElapsed,
				blinking = (blinks[i] != null),
				personalPoint = (s.Slots[i].HasSafePoint ? new Vector3?(s.Slots[i].SafePoint) : ((Vector3?)null)),
				footsteps = s.Checkpoints?.Describe(s.Slots[i]),
				landingSource = entry?.LandingSource,
				landingPoint = entry?.LandingPoint,
				nativeMarker = s.Slots[i].Data?.hazardRespawnLocation,
				nativeFacing = s.Slots[i].Data?.hazardRespawnFacing
			};
		}
		return new
		{
			players = array,
			error = LastError
		};
	}
}
