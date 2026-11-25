using System;
using GlobalEnums;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal sealed class BellwayDeparture
{
	internal sealed class Ticket
	{
		internal readonly PlayerSlot Player;

		internal readonly ActorPreparation Actor;

		internal readonly ActorPreparation Campaign;

		internal readonly Fsm Machine;

		internal readonly string Destination;

		internal object? Request;

		internal FsmState? Fade;

		internal StagTravel? Host;

		internal int ControlVersion;

		internal float Waiting;

		internal float Age;

		internal bool Cutscene;

		internal Ticket(LocalSession s, PlayerSlot player, Fsm machine, string destination)
		{
			Player = player;
			Actor = new ActorPreparation(s, player);
			Campaign = new ActorPreparation(s, s.Primary);
			Machine = machine;
			Destination = destination;
		}
	}

	private readonly LocalSession s;

	private readonly Func<PlayerSlot, bool> canDepart;

	private readonly Action<string> fallback;

	private readonly Action<Ticket, string> abort;

	private readonly Action<StagTravel> suppress;

	private readonly Func<bool>? loadStarted;

	private static readonly FieldAccess.InstanceField<FastTravelCutscene, bool> StartedTransition = FieldAccess.Instance<FastTravelCutscene, bool>("hasStartedTransition");

	private static readonly WeakRecoveryBackend Controls = new WeakRecoveryBackend();

	private Ticket? pending;

	private Ticket? awaitingLoad;

	internal BellwayDeparture(LocalSession s, Func<PlayerSlot, bool> canDepart, Action<string> fallback, Action<Ticket, string>? abort = null, Action<StagTravel>? suppress = null, Func<bool>? loadStarted = null)
	{
		this.s = s;
		this.canDepart = canDepart;
		this.fallback = fallback;
		this.abort = abort ?? new Action<Ticket, string>(CancelDeparture);
		this.suppress = suppress ?? new Action<StagTravel>(SuppressLateCutscene);
		this.loadStarted = loadStarted;
	}

	internal Ticket? Arm(OpenFastTravelUI action, PlayerSlot player)
	{
		if (pending == null && awaitingLoad == null)
		{
			Fsm fsm = action.Fsm;
			if (fsm != null && action.StoreLocation.Value is FastTravelLocations fastTravelLocations && fastTravelLocations != FastTravelLocations.None)
			{
				string sceneName = FastTravelScenes.GetSceneName(fastTravelLocations);
				if (sceneName != null && sceneName.Length > 0)
				{
					Ticket ticket = new Ticket(s, player, fsm, sceneName);
					ticket.Request = s.InteractionRouting.HoldBellway(fsm, player, ticket);
					if (ticket.Request == null)
					{
						return null;
					}
					pending = ticket;
					Report(ticket, "confirmed station " + sceneName);
					return ticket;
				}
			}
		}
		return null;
	}

	private bool Current(Ticket ticket)
	{
		if (ticket.Actor.Current && ticket.Campaign.Current)
		{
			return s.InteractionRouting.OwnsBellway(ticket.Request, ticket);
		}
		return false;
	}

	internal PlayerSlot? Owner(Fsm machine)
	{
		Ticket ticket = pending;
		if (ticket == null || ticket.Machine != machine || !Current(ticket))
		{
			return null;
		}
		return ticket.Player;
	}

	internal void ObserveFade(PlayerSlot actor, FsmStateAction? action)
	{
		Ticket ticket = pending;
		if (ticket != null && ticket.Fade == null && action is SendMessage { functionCall: var functionCall } && !(functionCall?.FunctionName != "RelinquishControl") && ticket.Player == actor && action.Fsm == ticket.Machine && !(action.State?.Name != "Fade") && action.State == ticket.Machine.ActiveState && Current(ticket) && actor.Hero.controlReqlinquished)
		{
			ticket.Fade = action.State;
			ticket.ControlVersion = HeroController.ControlVersion;
			Report(ticket, "station entered Fade with initiating body");
		}
	}

	internal void CutsceneStarted(StagTravel? host = null)
	{
		Ticket ticket = pending;
		if (ticket != null && !ticket.Cutscene && Current(ticket) && ((object)host == null || string.Equals(s.Primary.Data.nextScene, ticket.Destination, StringComparison.Ordinal)))
		{
			ticket.Cutscene = true;
			ticket.Host = host;
			ticket.Waiting = 0f;
			Report(ticket, "native travel animation started");
		}
	}

	internal void WorldStarted()
	{
		Ticket ticket = pending;
		if (ticket != null)
		{
			Report(ticket, "scene transition started");
			Clear(ticket);
		}
	}

	internal void Tick(float delta, bool advancing)
	{
		Ticket ticket = awaitingLoad;
		if (ticket != null)
		{
			if (ticket.Campaign.Current)
			{
				Func<bool>? func = loadStarted;
				if (func == null || !func())
				{
					if (advancing && delta > 0f && PartyMath.Finite(delta))
					{
						ticket.Waiting += delta;
					}
					if (ticket.Waiting >= 3f)
					{
						awaitingLoad = null;
						abort(ticket, "el juego rechazó la salida de emergencia");
					}
					return;
				}
			}
			awaitingLoad = null;
			return;
		}
		Ticket ticket2 = pending;
		if (ticket2 == null)
		{
			return;
		}
		if (!Current(ticket2))
		{
			Clear(ticket2);
		}
		else
		{
			if (!advancing || delta <= 0f || !PartyMath.Finite(delta))
			{
				return;
			}
			ticket2.Age += delta;
			bool flag = OwnsFade(ticket2);
			if (!ticket2.Cutscene && !flag)
			{
				if (ticket2.Age >= 15f)
				{
					Abort(ticket2, "la salida de la estación no avanzó");
				}
				return;
			}
			ticket2.Waiting += delta;
			float num = (ticket2.Cutscene ? 20f : 5f);
			if (ticket2.Waiting < num)
			{
				return;
			}
			if (!canDepart(ticket2.Player))
			{
				if (ticket2.Waiting >= num + 10f)
				{
					Abort(ticket2, "el grupo no pudo salir de la estación");
				}
			}
			else
			{
				if (!Current(ticket2))
				{
					return;
				}
				Clear(ticket2);
				Report(ticket2, (ticket2.Cutscene ? "native animation stalled" : "native animation did not start") + "; loading " + ticket2.Destination + " through its Bellway gate");
				try
				{
					StagTravel host = ticket2.Host;
					if ((object)host != null)
					{
						suppress(host);
					}
					if (loadStarted != null)
					{
						ticket2.Waiting = 0f;
						awaitingLoad = ticket2;
					}
					using (s.Context.Enter(s.Primary))
					{
						fallback(ticket2.Destination);
					}
				}
				catch (Exception ex)
				{
					awaitingLoad = null;
					abort(ticket2, "falló la carga: " + ex.GetBaseException().Message);
				}
			}
		}
	}

	private static bool OwnsFade(Ticket ticket)
	{
		if (ticket.Fade != null && ticket.Machine.ActiveState == ticket.Fade)
		{
			return OwnsControl(ticket);
		}
		return false;
	}

	private static bool OwnsControl(Ticket ticket)
	{
		if (ticket.Fade != null && ticket.Actor.Current && ticket.Player.Hero.controlReqlinquished)
		{
			return ticket.Player.ControlVersion == ticket.ControlVersion;
		}
		return false;
	}

	private void Abort(Ticket ticket, string reason)
	{
		Clear(ticket);
		abort(ticket, reason);
	}

	private static void SuppressLateCutscene(StagTravel host)
	{
		StartedTransition.Set(host, value: true);
		TravelCutsceneInputs.Release(host);
	}

	private void CancelDeparture(Ticket ticket, string reason)
	{
		Report(ticket, "station recovery: " + reason);
		if (!ticket.Campaign.Current || !s.Manager || s.Manager.IsInSceneTransition)
		{
			return;
		}
		s.Status = "Viaje en Bellway cancelado. Vuelve a abrir el mapa para intentarlo de nuevo.";
		RoutineErrors routineErrors = default;
		StagTravel host = ticket.Host;
		if ((object)host != null)
		{
			try
			{
				suppress(host);
			}
			catch (Exception error)
			{
				routineErrors.Add(error);
			}
			try
			{
				if ((bool)host)
				{
					host.StopAllCoroutines();
				}
			}
			catch (Exception error2)
			{
				routineErrors.Add(error2);
			}
		}
		bool flag = OwnsControl(ticket);
		try
		{
			object request = ticket.Request;
			if (request != null)
			{
				s.InteractionRouting.CancelActivation(request);
			}
		}
		catch (Exception error3)
		{
			routineErrors.Add(error3);
		}
		if (OwnsControl(ticket))
		{
			try
			{
				using (s.Context.Enter(ticket.Player))
				{
					if (HeroController.ControlVersion == ticket.ControlVersion && Controls.CanRestore(ticket.Player))
					{
						ticket.Player.Hero.RegainControl(allowInput: false);
					}
				}
			}
			catch (Exception error4)
			{
				routineErrors.Add(error4);
			}
		}
		try
		{
			if (flag && ticket.Actor.Current && s.Manager.GameState == GameState.PLAYING)
			{
				s.Manager.FadeSceneIn();
			}
		}
		catch (Exception error5)
		{
			routineErrors.Add(error5);
		}
		try
		{
			routineErrors.Throw("Bellway recovery cleanup failed.");
		}
		catch (Exception ex)
		{
			Report(ticket, "station cleanup: " + ex.GetBaseException().Message);
		}
	}

	internal void Clear(Ticket? only = null)
	{
		if (only == null)
		{
			awaitingLoad = null;
		}
		Ticket ticket = pending;
		if (ticket != null && (only == null || only == ticket))
		{
			pending = null;
			s.InteractionRouting.ReleaseBellway(ticket.Request, ticket);
		}
	}

	private void Report(Ticket ticket, string stage)
	{
		s.ReportFlow("travel", stage, ticket.Player.Index + 1);
	}
}
