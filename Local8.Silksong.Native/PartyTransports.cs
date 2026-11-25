using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using GlobalEnums;
using HutongGames.PlayMaker;
using Local8.Silksong.Core;
using TeamCherry.NestedFadeGroup;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyTransports
{
	private sealed class Travel : ITransportRoutine, IEnumerator, IDisposable
	{
		private sealed class Passenger
		{
			internal PlayerSlot Player;

			internal ActorPreparation Identity;

			internal TransportBody Body;

			internal bool Landed;
		}

		private readonly PartyTransports owner;

		private readonly PlayerSlot pilot;

		private readonly ActorPreparation identity;

		private readonly IEnumerator native;

		private readonly object? visual;

		private readonly List<Passenger> passengers = new List<Passenger>(8);

		private IDisposable? scene;

		private bool started;

		private bool disposed;

		private bool stepping;

		private bool pending;

		private bool completed;

		private bool nativeDone;

		private object? current;

		private double elapsed;

		internal readonly object Host;

		internal readonly object Target;

		internal int Count => passengers.Count;

		internal bool ValidPilot
		{
			get
			{
				if (identity.Current)
				{
					return owner.Eligible(pilot);
				}
				return false;
			}
		}

		public object? Current => current;

		internal Travel(PartyTransports owner, object host, object target, PlayerSlot pilot, IEnumerator native, object? visual)
		{
			this.owner = owner;
			Host = host;
			Target = target;
			this.pilot = pilot;
			identity = new ActorPreparation(owner.s, pilot);
			this.native = native;
			this.visual = visual;
		}

		internal bool Has(PlayerSlot p)
		{
			if (disposed)
			{
				return false;
			}
			foreach (Passenger passenger in passengers)
			{
				if (CurrentPassenger(passenger) && passenger.Player == p)
				{
					return true;
				}
			}
			return false;
		}

		internal void Watch(float delta, bool advancing)
		{
			if (started && advancing && PartyMath.Finite(delta) && !(delta <= 0f))
			{
				elapsed += Math.Min(delta, 0.15);
				double a = owner.backend.Timeout(Host, Target);
				if (!PartyMath.Finite(a))
				{
					a = 30.0;
				}
				if (!(elapsed <= PartyMath.Clamp(a, 10.0, 600.0)))
				{
					owner.LastError = "El viaje se interrumpió antes de terminar; se han restaurado los participantes.";
					Dispose();
				}
			}
		}

		private bool CurrentPassenger(Passenger p)
		{
			return p.Identity.Current;
		}

		private bool Capturing(PlayerSlot p, ActorPreparation captured)
		{
			if (!disposed && captured.Current)
			{
				return owner.Eligible(p);
			}
			return false;
		}

		private bool ContinueTravel()
		{
			if (disposed)
			{
				return false;
			}
			if (ValidPilot && owner.backend.Active(Host) && owner.backend.Active(Target))
			{
				return true;
			}
			Dispose();
			return false;
		}

		private bool AbortDeparture()
		{
			owner.LastError = "El grupo inició otra interacción antes de salir; se ha cancelado el viaje.";
			owner.s.Status = owner.LastError;
			Dispose();
			return false;
		}

		private bool ContinueDeparture()
		{
			if (ContinueTravel())
			{
				if (!owner.CanDepart())
				{
					return AbortDeparture();
				}
				return true;
			}
			return false;
		}

		public bool MoveNext()
		{
			if (!ContinueTravel())
			{
				return false;
			}
			stepping = true;
			try
			{
				LocalSession s = owner.s;
				if (!started)
				{
					if (!ContinueDeparture())
					{
						return false;
					}
					started = true;
					owner.backend.ResetCamera();
					if (!ContinueDeparture())
					{
						return false;
					}
					(PlayerSlot, ActorPreparation)[] array = (from p in s.Slots.Where(owner.Eligible)
						select (p: p, identity: new ActorPreparation(s, p))).ToArray();
					for (int num = 0; num < array.Length; num++)
					{
						var (playerSlot, captured) = array[num];
						if (!Capturing(playerSlot, captured))
						{
							continue;
						}
						if (!DepartureFree(s, playerSlot))
						{
							return AbortDeparture();
						}
						s.Rescue.Cancel(playerSlot, returnToSafety: false);
						if (!Capturing(playerSlot, captured))
						{
							continue;
						}
						if (!DepartureFree(s, playerSlot))
						{
							return AbortDeparture();
						}
						s.Transitions.Cancel(playerSlot);
						if (!Capturing(playerSlot, captured))
						{
							continue;
						}
						if (!DepartureFree(s, playerSlot))
						{
							return AbortDeparture();
						}
						s.Platforms?.Detach(playerSlot);
						if (!Capturing(playerSlot, captured))
						{
							continue;
						}
						if (!DepartureFree(s, playerSlot))
						{
							return AbortDeparture();
						}
						s.Benches.Retire(playerSlot);
						if (!Capturing(playerSlot, captured))
						{
							continue;
						}
						if (!DepartureFree(s, playerSlot))
						{
							return AbortDeparture();
						}
						using (s.Context.Enter(playerSlot))
						{
							if (Capturing(playerSlot, captured))
							{
								if (!DepartureFree(s, playerSlot))
								{
									return AbortDeparture();
								}
								TransportBody body = owner.backend.Capture(playerSlot, playerSlot == pilot);
								passengers.Add(new Passenger
								{
									Player = playerSlot,
									Identity = captured,
									Body = body
								});
								if (!ContinueTravel())
								{
									return false;
								}
							}
						}
					}
					scene = owner.backend.Scene(Host, Target, pilot, visual);
					if (!ContinueTravel())
					{
						return false;
					}
					s.Trace?.Record("transport", "Weaver departure: " + passengers.Count + " participants", pilot.Index + 1);
				}
				if (!nativeDone)
				{
					using (s.Context.Enter(pilot))
					{
						try
						{
							nativeDone = !native.MoveNext();
						}
						finally
						{
							foreach (Passenger passenger3 in passengers)
							{
								if (passenger3.Player == pilot && CurrentPassenger(passenger3))
								{
									passenger3.Body.NativeStep();
								}
							}
						}
					}
					if (!ContinueTravel())
					{
						return false;
					}
					current = (nativeDone ? null : native.Current);
				}
				bool flag = true;
				Passenger[] array2 = passengers.ToArray();
				foreach (Passenger passenger2 in array2)
				{
					if (!ContinueTravel())
					{
						return false;
					}
					if (!CurrentPassenger(passenger2) || passenger2.Player.Down)
					{
						Retire(passenger2.Player);
						continue;
					}
					using (s.Context.Enter(passenger2.Player))
					{
						if (nativeDone && !passenger2.Landed)
						{
							passenger2.Landed = passenger2.Player == pilot || passenger2.Body.Land(pilot);
						}
						if (!ContinueTravel())
						{
							return false;
						}
						if (!passenger2.Landed)
						{
							passenger2.Body.Hold(pilot);
						}
						if (!ContinueTravel())
						{
							return false;
						}
						flag &= passenger2.Landed;
					}
				}
				if (nativeDone & flag)
				{
					completed = true;
					Dispose();
					return false;
				}
				return true;
			}
			catch (Exception ex)
			{
				owner.LastError = ex.ToString();
				Dispose();
				throw;
			}
			finally
			{
				stepping = false;
				if (pending)
				{
					Release();
				}
			}
		}

		internal void Retire(PlayerSlot p)
		{
			if (p == pilot)
			{
				Dispose();
				return;
			}
			Passenger[] array = passengers.ToArray();
			foreach (Passenger passenger in array)
			{
				if (passenger.Player != p)
				{
					continue;
				}
				passengers.Remove(passenger);
				if (CurrentPassenger(passenger))
				{
					using (owner.s.Context.Enter(p))
					{
						passenger.Body.Release(passenger.Landed);
					}
				}
			}
		}

		public void Reset()
		{
			throw new NotSupportedException();
		}

		public void Dispose()
		{
			if (!disposed)
			{
				disposed = true;
				pending = true;
				if (!stepping)
				{
					Release();
				}
			}
		}

		private void Release()
		{
			pending = false;
			owner.initiators.Remove(Host);
			LocalSession s = owner.s;
			Clean(() =>
			{
				if (identity.Current)
				{
					using (s.Context.Enter(pilot))
					{
						(native as IDisposable)?.Dispose();
					}
				}
			});
			Passenger[] array = passengers.ToArray();
			foreach (Passenger p in array)
			{
				if (!CurrentPassenger(p))
				{
					continue;
				}
				Clean(() =>
				{
					using (s.Context.Enter(p.Player))
					{
						p.Body.Release(completed || p.Landed);
					}
				});
			}
			passengers.Clear();
			Clean(() =>
			{
				if (completed && scene is ITransportScene transportScene)
				{
					transportScene.Arrived();
				}
				scene?.Dispose();
			});
			scene = null;
			Clean(owner.backend.ResetCamera);
			current = null;
			owner.travels.Remove(this);
			s.Trace?.Record("transport", completed ? "Weaver arrival" : "Weaver interrupted", pilot.Index + 1);
			void Clean(Action action)
			{
				try
				{
					action();
				}
				catch (Exception ex)
				{
					owner.LastError = ex.ToString();
				}
			}
		}
	}

	private sealed class NativeBackend : TransportBackend
	{
		private sealed class Body : TransportBody
		{
			private readonly LocalSession s;

			private readonly PlayerSlot p;

			private readonly bool pilot;

			private readonly bool simulated;

			private readonly bool gravity;

			private readonly bool control;

			private readonly bool animation;

			private readonly bool invulnerable;

			private readonly Vector3 origin;

			private readonly ActorVeil veil;

			private readonly PartyProtection.Token protection;

			private int controlVersion;

			private int animationVersion;

			private bool released;

			private bool observed;

			internal Body(LocalSession s, PlayerSlot p, bool pilot)
			{
				this.s = s;
				this.p = p;
				this.pilot = pilot;
				HeroController hero = p.Hero;
				origin = hero.transform.position;
				simulated = p.Simulation.Desired(hero.Body.simulated);
				gravity = hero.IsGravityApplied;
				control = hero.controlReqlinquished;
				invulnerable = hero.cState.invulnerable;
				HeroAnimationController component = hero.GetComponent<HeroAnimationController>();
				animation = (bool)component && component.controlEnabled;
				veil = new ActorVeil(hero.gameObject);
				protection = s.Protection.Acquire(p);
				controlVersion = HeroController.ControlVersion + 1;
				animationVersion = hero.AnimationControlVersion + 1;
				try
				{
					if (!pilot)
					{
						hero.RelinquishControl();
						controlVersion = HeroController.ControlVersion;
						hero.StopAnimationControl();
						animationVersion = hero.AnimationControlVersion;
						hero.AffectedByGravity(gravityApplies: false);
						s.SetSimulation(p, value: false);
						veil.Hide();
					}
				}
				catch
				{
					Release(completed: false);
					throw;
				}
			}

			internal override void NativeStep()
			{
				if (pilot && !observed)
				{
					observed = true;
					controlVersion = HeroController.ControlVersion;
					animationVersion = p.Hero.AnimationControlVersion;
				}
			}

			internal override void Hold(PlayerSlot leader)
			{
				if (!pilot)
				{
					veil.Hide();
					p.Hero.Body.linearVelocity = Vector2.zero;
					p.Hero.transform.position = leader.Hero.transform.position;
				}
			}

			internal override bool Land(PlayerSlot leader)
			{
				if (!s.Landing.Near(leader, p, out var point))
				{
					point = leader.Hero.transform.position;
					if (!s.Landing.Supported(point, p, shareFloor: true))
					{
						return false;
					}
				}
				p.Hero.transform.position = point;
				p.SafePoint = point;
				p.HasSafePoint = true;
				return true;
			}

			internal override void Release(bool completed)
			{
				if (released)
				{
					return;
				}
				released = true;
				HeroController h = p.Hero;
				try
				{
					List<Exception> errors = new List<Exception>();
					if (!completed)
					{
						Clean(() =>
						{
							h.transform.position = origin;
						});
					}
					Clean(() =>
					{
						if (!control && HeroController.ControlVersion == controlVersion && h.controlReqlinquished && !h.IsBlocked(HeroLockStates.ControlLocked))
						{
							h.RegainControl();
						}
					});
					Clean(() =>
					{
						if (animation && h.AnimationControlVersion == animationVersion)
						{
							h.StartAnimationControl(animationVersion);
						}
					});
					Clean(() =>
					{
						if (gravity && HeroController.ControlVersion == controlVersion && !h.IsGravityApplied && !h.IsBlocked(HeroLockStates.GravityLocked))
						{
							h.AffectedByGravity(gravityApplies: true);
						}
					});
					Clean(() =>
					{
						if (HeroController.ControlVersion == controlVersion)
						{
							if (!invulnerable && h.cState.invulnerable)
							{
								h.cState.invulnerable = false;
							}
							else if (invulnerable && !h.cState.invulnerable)
							{
								h.cState.invulnerable = true;
							}
						}
					});
					Clean(() =>
					{
						s.SetSimulation(p, simulated);
					});
					Clean(veil.Restore);
					Clean(h.ResetVelocity);
					Clean(p.Actions.ClearInputState);
					Array.Clear(p.Queue, 0, p.Queue.Length);
					p.ForceDreamRepress = true;
					if (completed)
					{
						Clean(() =>
						{
							s.Protection.Grant(p, s.Settings.RecoveryProtection.Value);
						});
					}
					if (errors.Count > 0)
					{
						throw new AggregateException("Transport body cleanup", errors);
					}
					void Clean(Action action)
					{
						try
						{
							action();
						}
						catch (Exception item)
						{
							errors.Add(item);
						}
					}
				}
				finally
				{
					protection.Dispose();
				}
			}
		}

		private sealed class SceneLease : ITransportScene, IDisposable
		{
			private readonly WeaverLift host;

			private readonly WeaverLift target;

			private readonly IDisposable camera;

			private readonly AppearanceRootLease? art;

			private readonly NestedFadeGroupBase? glows;

			private readonly float alpha;

			private bool disposed;

			private bool arrived;

			private static readonly FieldAccess.StaticField<WeaverLift> Teleporting = FieldAccess.Static<WeaverLift>(typeof(WeaverLift), "_isTeleportingLift");

			private static readonly FieldAccess.InstanceField<WeaverLift, Coroutine?> Routine = FieldAccess.Instance<WeaverLift, Coroutine>("teleportRoutine");

			private static readonly FieldAccess.InstanceField<WeaverLift, GameObject> Double = FieldAccess.Instance<WeaverLift, GameObject>("heroTeleportObject");

			private static readonly FieldAccess.InstanceField<WeaverLift, GameObject> Pre = FieldAccess.Instance<WeaverLift, GameObject>("preTeleportActivate");

			private static readonly FieldAccess.InstanceField<WeaverLift, GameObject> Charge = FieldAccess.Instance<WeaverLift, GameObject>("chargeActivate");

			private static readonly Action<WeaverLift> Stop = FieldAccess.OpenMethod<Action<WeaverLift>>(typeof(WeaverLift), "ChargeUpStopped", Array.Empty<Type>());

			internal SceneLease(LocalSession s, WeaverLift host, WeaverLift target, PlayerSlot p, NestedFadeGroupBase? glows)
			{
				this.host = host;
				this.target = target;
				this.glows = glows;
				if ((bool)glows)
				{
					alpha = glows.AlphaSelf;
				}
				GameObject gameObject = Double.Get(host);
				if ((bool)gameObject)
				{
					try
					{
						art = new AppearanceRootLease(s, p, gameObject);
					}
					catch (Exception ex)
					{
						s.Appearance.LastError = "Doble del ascensor: " + ex.GetBaseException().Message;
					}
				}
				camera = s.LiftCameras.BeginWeaver(host);
			}

			public void Arrived()
			{
				arrived = true;
			}

			public void Dispose()
			{
				if (disposed)
				{
					return;
				}
				disposed = true;
				List<Exception> errors = new List<Exception>();
				try
				{
					Clean(camera.Dispose);
					if ((bool)host)
					{
						Clean(() =>
						{
							Routine.Set(host, null);
						});
						Clean(() =>
						{
							Stop(host);
						});
						FieldAccess.InstanceField<WeaverLift, GameObject>[] array = new FieldAccess.InstanceField<WeaverLift, GameObject>[3] { Double, Pre, Charge };
						foreach (FieldAccess.InstanceField<WeaverLift, GameObject> field in array)
						{
							Clean(() =>
							{
								GameObject gameObject = field.Get(host);
								if ((bool)gameObject)
								{
									gameObject.SetActive(value: false);
								}
							});
						}
						Clean(host.CancelTransport);
					}
					if ((bool)target)
					{
						Clean(target.CancelTransport);
					}
					if (!arrived && (bool)glows)
					{
						Clean(() =>
						{
							glows.FadeTo(alpha, 0f);
						});
					}
					Clean(() =>
					{
						if ((object)Teleporting.Get() == host)
						{
							Teleporting.Set(null);
						}
					});
				}
				finally
				{
					Clean(() =>
					{
						art?.Dispose();
					});
				}
				if (errors.Count <= 0)
				{
					return;
				}
				throw new AggregateException("Transport scene cleanup", errors);
				void Clean(Action action)
				{
					try
					{
						action();
					}
					catch (Exception item)
					{
						errors.Add(item);
					}
				}
			}
		}

		private readonly LocalSession s;

		private static readonly FieldAccess.InstanceField<WeaverLift, float> Wait = FieldAccess.Instance<WeaverLift, float>("teleportWait");

		private static readonly FieldAccess.InstanceField<WeaverLift, float> Duration = FieldAccess.Instance<WeaverLift, float>("teleportDuration");

		private static readonly FieldAccess.InstanceField<WeaverLift, float> Arrival = FieldAccess.Instance<WeaverLift, float>("arriveWait");

		internal NativeBackend(LocalSession s)
		{
			this.s = s;
		}

		internal override void Track(Component host, PartyTransports owner)
		{
			TransportLifetime transportLifetime = host.GetComponent<TransportLifetime>() ?? host.gameObject.AddComponent<TransportLifetime>();
			transportLifetime.Owner = owner;
			transportLifetime.Host = host;
		}

		internal override bool Active(object host)
		{
			if (host is Behaviour behaviour && (bool)behaviour)
			{
				return behaviour.isActiveAndEnabled;
			}
			return false;
		}

		internal override bool Available(PlayerSlot p)
		{
			if ((bool)p.Hero && !p.Hero.cState.dead && !p.Hero.cState.hazardDeath)
			{
				return !p.Hero.cState.transitioning;
			}
			return false;
		}

		private void RequireDepartureFree(PlayerSlot p)
		{
			if (!ReadyForTrip(s, p) || p.Hero.cState.dead || p.Hero.cState.hazardDeath || p.Hero.cState.transitioning || !DepartureFree(s, p))
			{
				throw new InvalidOperationException("El jugador dejó de estar libre durante la preparación del viaje.");
			}
		}

		internal override TransportBody Capture(PlayerSlot p, bool pilot)
		{
			ActorPreparation actorPreparation = new ActorPreparation(s, p);
			actorPreparation.Require();
			RequireDepartureFree(p);
			actorPreparation.CancelActions(preserveDamage: true);
			RequireDepartureFree(p);
			if (!p.Hero)
			{
				throw new InvalidOperationException("El cuerpo desapareció durante la preparación del viaje.");
			}
			return new Body(s, p, pilot);
		}

		internal override IDisposable Scene(object host, object target, PlayerSlot pilot, object? visual)
		{
			return new SceneLease(s, (WeaverLift)host, (WeaverLift)target, pilot, visual as NestedFadeGroupBase);
		}

		internal override IEnumerable<object> MenuReaders(object map)
		{
			return TravelMenuViews.Readers(map);
		}

		internal override PlayerSlot? MenuSource(Fsm? fsm, out bool retired)
		{
			PlayerSlot playerSlot = s.Resolve(fsm);
			retired = playerSlot == null && fsm != null && s.RetiredSource(fsm.GameObject);
			return playerSlot;
		}

		internal override Func<bool> MenuReadiness(PlayerSlot player)
		{
			TravelMenuReadiness permission = new TravelMenuReadiness(s, player);
			return () => permission.Current;
		}

		internal override object? MenuPane(object map)
		{
			return TravelMenuViews.Pane(map);
		}

		internal override bool MenuMapAlive(object map)
		{
			if (map is Component component)
			{
				return component;
			}
			return false;
		}

		internal override bool MenuCancelItem(object map, UISelectionListItem item)
		{
			return TravelMenuViews.CancelItem(map, item);
		}

		internal override void CloseMenu(object map)
		{
			TravelMenuViews.Close(map);
		}

		internal override void DepartBellway(string destination)
		{
			s.Manager.BeginSceneTransition(new GameManager.SceneLoadInfo
			{
				SceneName = destination,
				EntryGateName = "door_fastTravelExit"
			});
		}

		internal override void ResetCamera()
		{
			s.Camera.Reset();
		}

		internal override double Timeout(object host, object target)
		{
			return Wait.Get((WeaverLift)host) + Duration.Get((WeaverLift)host) + Arrival.Get((WeaverLift)target) + 20f;
		}
	}

	private readonly LocalSession s;

	private readonly TransportBackend backend;

	internal readonly PartyHarpoons Harpoons;

	internal readonly TravelMenus Menus;

	internal readonly TravelCutsceneInputs CutsceneInputs;

	private readonly HashSet<Travel> travels = new HashSet<Travel>();

	private readonly Dictionary<object, ActorHandle> initiators = new Dictionary<object, ActorHandle>(ReferenceComparer<object>.Instance);

	private readonly Dictionary<MonoBehaviour, (HeroController hero, HeroController.HeroInPosition original, HeroController.HeroInPosition wrapped)> subscriptions = new Dictionary<MonoBehaviour, (HeroController, HeroController.HeroInPosition, HeroController.HeroInPosition)>(ReferenceComparer<MonoBehaviour>.Instance);

	internal string LastError = "";

	internal bool Busy => travels.Count > 0;

	internal PartyTransports(LocalSession s)
		: this(s, new NativeBackend(s))
	{
	}

	internal PartyTransports(LocalSession s, TransportBackend backend)
	{
		this.s = s;
		this.backend = backend;
		Harpoons = new PartyHarpoons(s);
		Menus = new TravelMenus(s, this, backend);
		CutsceneInputs = new TravelCutsceneInputs(this, backend);
	}

	internal bool Has(PlayerSlot p)
	{
		foreach (Travel travel in travels)
		{
			if (travel.Has(p))
			{
				return true;
			}
		}
		return false;
	}

	private static bool ReadyForTrip(LocalSession s, PlayerSlot p)
	{
		if (s.IsCurrent(p) && p.Requested && p.Ready && !p.Down && p.Error.Length == 0)
		{
			return p.Data.health > 0;
		}
		return false;
	}

	private bool Eligible(PlayerSlot p)
	{
		if (ReadyForTrip(s, p))
		{
			return backend.Available(p);
		}
		return false;
	}

	private static bool DepartureFree(LocalSession s, PlayerSlot p)
	{
		HeroController hero = p.Hero;
		if (!p.WaitingForExit && !p.Data.atBench && !p.Data.isInventoryOpen && !s.Rescue.IsGhost(p) && !hero.controlReqlinquished && !hero.cState.isInCutsceneMovement && !hero.IsBlocked(HeroLockStates.ControlLocked))
		{
			return !hero.IsBlocked(HeroLockStates.GravityLocked);
		}
		return false;
	}

	internal bool CanDepart()
	{
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot p in slots)
		{
			if (Eligible(p) && !DepartureFree(s, p))
			{
				return false;
			}
		}
		return true;
	}

	internal bool CanConfirmMap(PlayerSlot initiator)
	{
		if (Busy)
		{
			return false;
		}
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot != initiator && ReadyForTrip(s, playerSlot) && (!backend.Available(playerSlot) || playerSlot.Hero.cState.hazardRespawning || playerSlot.Hero.cState.isBinding || playerSlot.Hero.cState.recoiling || !DepartureFree(s, playerSlot)))
			{
				return false;
			}
		}
		return true;
	}

	internal void Charge(object host, PlayerSlot p)
	{
		if (!Busy && Eligible(p))
		{
			initiators[host] = p.Handle;
		}
	}

	internal PlayerSlot? Pilot(object host)
	{
		if (initiators.TryGetValue(host, out var value))
		{
			if (!s.Registry.IsCurrent(value) || !(s.Slots[value.Slot].Handle == value) || !Eligible(s.Slots[value.Slot]))
			{
				return null;
			}
			return s.Slots[value.Slot];
		}
		PlayerSlot playerSlot = (s.Context.IsTargetSelection ? s.Primary : (s.Context.Current ?? s.Primary));
		if (!Eligible(playerSlot))
		{
			return null;
		}
		return playerSlot;
	}

	internal IEnumerator Wrap(object host, object target, IEnumerator native, object? visual = null)
	{
		PlayerSlot playerSlot = Pilot(host);
		if (Busy || playerSlot == null)
		{
			return PartyDeath.Empty();
		}
		Travel travel = new Travel(this, host, target, playerSlot, native, visual);
		travels.Add(travel);
		return travel;
	}

	internal void Track(Component host)
	{
		backend.Track(host, this);
	}

	internal void Subscribe(MonoBehaviour lift, HeroController hero, HeroController.HeroInPosition callback)
	{
		Unsubscribe(lift);
		ActorHandle handle = s.Primary.Handle;
		HeroController.HeroInPosition wrapped = null;
		wrapped = (bool force) =>
		{
			if (subscriptions.TryGetValue(lift, out (HeroController, HeroController.HeroInPosition, HeroController.HeroInPosition) value2) && (object)value2.Item3 == wrapped)
			{
				Unsubscribe(lift);
				if (!(handle != s.Primary.Handle) && s.IsCurrent(s.Primary) && (object)hero == s.Primary.Hero && backend.Active(lift))
				{
					using (s.Context.Enter(s.Primary))
					{
						callback(force);
					}
				}
			}
		};
		subscriptions[lift] = (hero, callback, wrapped);
		try
		{
			hero.heroInPosition += wrapped;
			Track(lift);
		}
		catch
		{
			if (subscriptions.TryGetValue(lift, out (HeroController, HeroController.HeroInPosition, HeroController.HeroInPosition) value) && (object)value.Item3 == wrapped)
			{
				Unsubscribe(lift);
			}
			throw;
		}
	}

	internal void Unsubscribe(MonoBehaviour lift)
	{
		if (subscriptions.TryGetValue(lift, out (HeroController, HeroController.HeroInPosition, HeroController.HeroInPosition) value))
		{
			subscriptions.Remove(lift);
			value.Item1.heroInPosition -= value.Item3;
		}
	}

	internal void RemoveSubscription(HeroController hero, HeroController.HeroInPosition callback)
	{
		KeyValuePair<MonoBehaviour, (HeroController, HeroController.HeroInPosition, HeroController.HeroInPosition)>[] array = subscriptions.ToArray();
		for (int i = 0; i < array.Length; i++)
		{
			KeyValuePair<MonoBehaviour, (HeroController, HeroController.HeroInPosition, HeroController.HeroInPosition)> keyValuePair = array[i];
			if ((object)keyValuePair.Value.Item1 == hero && (Delegate)keyValuePair.Value.Item2 == (Delegate)callback)
			{
				Unsubscribe(keyValuePair.Key);
				return;
			}
		}
		hero.heroInPosition -= callback;
	}

	internal void Tick()
	{
		bool flag = (bool)s.Manager && !s.Manager.isPaused && !s.PanelOpen && !s.Inventory.Active && !s.Manager.IsInSceneTransition && !s.Transitions.Starting && !s.Death.Active;
		if (flag)
		{
			GameState gameState = s.Manager.GameState;
			bool flag2 = ((gameState == GameState.PLAYING || gameState == GameState.CUTSCENE) ? true : false);
			flag = flag2;
		}
		bool advancing = flag;
		Menus.Departure.Tick(Time.unscaledDeltaTime, advancing);
		Tick(Time.deltaTime, s.GameplayAllowed, tickDeparture: false);
	}

	internal void Tick(float delta, bool advancing)
	{
		Tick(delta, advancing, tickDeparture: true);
	}

	private void Tick(float delta, bool advancing, bool tickDeparture)
	{
		Harpoons.Tick();
		Menus.Tick();
		CutsceneInputs.Tick();
		if (tickDeparture)
		{
			Menus.Departure.Tick(delta, advancing);
		}
		Travel[] array = travels.ToArray();
		foreach (Travel travel in array)
		{
			if (!backend.Active(travel.Host) || !backend.Active(travel.Target) || !travel.ValidPilot)
			{
				travel.Dispose();
			}
			else
			{
				travel.Watch(delta, advancing);
			}
		}
		object[] array2 = initiators.Keys.ToArray();
		foreach (object obj in array2)
		{
			if (!backend.Active(obj))
			{
				initiators.Remove(obj);
			}
		}
		MonoBehaviour[] array3 = subscriptions.Keys.ToArray();
		foreach (MonoBehaviour monoBehaviour in array3)
		{
			if (!backend.Active(monoBehaviour))
			{
				Unsubscribe(monoBehaviour);
			}
		}
	}

	internal void Disable(object host)
	{
		Harpoons.Disable(host);
		Menus.Disable(host);
		CutsceneInputs.Disable(host);
		initiators.Remove(host);
		if (host is MonoBehaviour lift)
		{
			Unsubscribe(lift);
		}
		Travel[] array = travels.ToArray();
		foreach (Travel travel in array)
		{
			if (travel.Host == host || travel.Target == host)
			{
				travel.Dispose();
			}
		}
		WorldRoutine[] array2 = s.WorldRoutines.ToArray();
		foreach (WorldRoutine worldRoutine in array2)
		{
			if (worldRoutine.Host == host)
			{
				worldRoutine.Dispose();
			}
		}
	}

	internal void Retire(PlayerSlot p)
	{
		Harpoons.Retire(p);
		CutsceneInputs.Retire(p);
		Menus.Retire(p);
		Travel[] array = travels.ToArray();
		for (int i = 0; i < array.Length; i++)
		{
			array[i].Retire(p);
		}
		KeyValuePair<object, ActorHandle>[] array2 = initiators.ToArray();
		for (int i = 0; i < array2.Length; i++)
		{
			KeyValuePair<object, ActorHandle> keyValuePair = array2[i];
			if (keyValuePair.Value == p.Handle)
			{
				initiators.Remove(keyValuePair.Key);
			}
		}
	}

	internal void Clear()
	{
		Harpoons.Clear();
		Menus.Clear();
		CutsceneInputs.Clear();
		initiators.Clear();
		MonoBehaviour[] array = subscriptions.Keys.ToArray();
		foreach (MonoBehaviour lift in array)
		{
			Unsubscribe(lift);
		}
		Travel[] array2 = travels.ToArray();
		for (int i = 0; i < array2.Length; i++)
		{
			array2[i].Dispose();
		}
	}

	internal object Snapshot()
	{
		return new
		{
			active = travels.Count,
			passengers = travels.Sum((Travel t) => t.Count),
			harpoons = Harpoons.Snapshot(),
			menus = Menus.Snapshot(),
			travelCutsceneInputBlockers = CutsceneInputs.Count,
			pendingLiftSubscriptions = subscriptions.Keys.Count((MonoBehaviour h) => h is ManualLift),
			pendingTravelMenuSubscriptions = subscriptions.Keys.Count((MonoBehaviour h) => h is SpawnStagMenu),
			error = LastError
		};
	}
}
