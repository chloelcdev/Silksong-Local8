using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class NpcApproachLifetime
{
	private sealed class Ticket
	{
		internal readonly NpcApproachLifetime Service;

		internal readonly NPCControlBase Npc;

		internal readonly PlayerSlot Player;

		internal readonly ActorPreparation Identity;

		internal readonly object Request;

		internal bool Cancelled;

		internal bool Arrived;

		internal bool Finished;

		internal bool ControlOwned;

		internal bool AnimationOwned;

		internal bool WalkingOwned;

		internal bool PreviousWalking;

		internal int ControlVersion;

		internal int AnimationVersion;

		internal int Depth;

		internal Ticket(NpcApproachLifetime service, NPCControlBase npc, PlayerSlot player, object request)
		{
			Service = service;
			Npc = npc;
			Player = player;
			Request = request;
			Identity = new ActorPreparation(service.s, player);
		}
	}

	private sealed class Cancellation : IDisposable
	{
		private readonly Ticket ticket;

		private readonly NativeContext.Lease lease;

		private bool disposed;

		internal Cancellation(Ticket t)
		{
			ticket = t;
			lease = t.Service.s.Context.Enter(t.Player);
			t.Cancelled = true;
			t.Depth++;
		}

		public void Dispose()
		{
			if (disposed)
			{
				return;
			}
			disposed = true;
			try
			{
				if (--ticket.Depth == 0)
				{
					ticket.Service.Finish(ticket);
				}
			}
			catch (Exception ex)
			{
				ticket.Service.s.Trace?.Record("native-exception", ex.ToString(), ticket.Player.Index + 1);
				if (ticket.Player.Index != 0)
				{
					ticket.Player.Error = ex.GetType().Name + ": " + ex.Message;
				}
				throw;
			}
			finally
			{
				lease.Dispose();
			}
		}
	}

	private static readonly ConditionalWeakTable<Action, Ticket> Completions = new ConditionalWeakTable<Action, Ticket>();

	private static readonly ConditionalWeakTable<NPCControlBase, Ticket> LastOwners = new ConditionalWeakTable<NPCControlBase, Ticket>();

	private readonly Dictionary<NPCControlBase, Ticket> active = new Dictionary<NPCControlBase, Ticket>(ReferenceComparer<NPCControlBase>.Instance);

	private readonly LocalSession s;

	private readonly NpcApproachBackend engine;

	private static readonly FieldAccess.InstanceField<NPCControlBase, Coroutine?> Move = FieldAccess.Instance<NPCControlBase, Coroutine>("moveHeroRoutine");

	private static readonly FieldAccess.InstanceField<NPCControlBase, bool> Waiting = FieldAccess.Instance<NPCControlBase, bool>("isWaitingToBegin");

	private static readonly FieldAccess.InstanceField<InteractableBase, bool> CheckVersion = FieldAccess.Instance<InteractableBase, bool>("checkControlVersion");

	private static readonly FieldAccess.InstanceField<InteractableBase, int> Expected = FieldAccess.Instance<InteractableBase, int>("expectedControlVersion");

	internal NpcApproachLifetime(LocalSession s, NpcApproachBackend? engine = null)
	{
		this.s = s;
		this.engine = engine ?? new NpcApproachBackend();
	}

	internal void Begin(NPCControlBase npc, Action callback)
	{
		PlayerSlot playerSlot = s.InteractionRouting.ApproachOwner(npc, out object token);
		if (playerSlot != null && token != null)
		{
			Ticket value = new Ticket(this, npc, playerSlot, token);
			active[npc] = value;
			LastOwners.Remove(npc);
			LastOwners.Add(npc, value);
			Completions.Remove(callback);
			Completions.Add(callback, value);
		}
	}

	private bool Current(Ticket t, bool cleanup = false)
	{
		if (LocalSession.Active == s && s.Bound && t.Identity.Current && s.InteractionRouting.ApproachCurrent(t.Request, t.Npc, cleanup) && active.TryGetValue(t.Npc, out Ticket value) && value == t && engine.Alive(t.Npc))
		{
			return engine.Alive(t.Player.Hero);
		}
		return false;
	}

	private Ticket? For(HeroController hero)
	{
		return active.Values.FirstOrDefault((Ticket t) => (object)t.Player.Hero == hero && !t.Cancelled && Current(t));
	}

	internal void Disable(InteractableBase source)
	{
		if (!(source is NPCControlBase key) || !active.TryGetValue(key, out Ticket value) || value.Cancelled || !Current(value))
		{
			engine.Disable(source);
			return;
		}
		HeroController hero = value.Player.Hero;
		int controlVersion = HeroController.ControlVersion;
		bool flag = value.ControlOwned && controlVersion == value.ControlVersion;
		bool flag2 = !hero.controlReqlinquished && s.Input.acceptingInput;
		engine.Disable(source);
		if (Current(value))
		{
			value.ControlOwned = flag2 | flag;
			value.ControlVersion = controlVersion + 1;
			CheckVersion.Set(source, value: true);
			Expected.Set(source, value.ControlOwned ? value.ControlVersion : controlVersion);
		}
	}

	internal void Stop(HeroController hero)
	{
		Ticket ticket = For(hero);
		bool flag = engine.Animated(hero);
		int animationControlVersion = hero.AnimationControlVersion;
		engine.Stop(hero);
		if (ticket != null && Current(ticket) && hero.AnimationControlVersion == animationControlVersion + 1)
		{
			ticket.AnimationOwned = flag || (ticket.AnimationOwned && ticket.AnimationVersion == animationControlVersion);
			ticket.AnimationVersion = hero.AnimationControlVersion;
		}
	}

	internal void Walk(HeroController hero, bool walking)
	{
		Ticket ticket = For(hero);
		if (ticket != null && !ticket.WalkingOwned)
		{
			ticket.PreviousWalking = engine.Walking(hero);
			ticket.WalkingOwned = true;
		}
		engine.Walk(hero, walking);
	}

	internal static void Complete(Action callback)
	{
		if (!Completions.TryGetValue(callback, out Ticket value))
		{
			callback();
		}
		else if (!value.Cancelled && !value.Arrived && !value.Finished && value.Service.Current(value))
		{
			using (value.Service.s.Context.Enter(value.Player))
			{
				callback();
			}
		}
	}

	internal void Arrive(NPCControlBase npc)
	{
		if (active.TryGetValue(npc, out Ticket value))
		{
			value.Arrived = true;
			active.Remove(npc);
		}
	}

	internal static bool StaleBody(NPCControlBase npc)
	{
		if (LastOwners.TryGetValue(npc, out Ticket value))
		{
			return !value.Identity.Current;
		}
		return false;
	}

	internal bool MayRestoreFacing(NPCControlBase npc, HeroController hero)
	{
		if (active.TryGetValue(npc, out Ticket value))
		{
			if (Current(value, cleanup: true) && (object)value.Player.Hero == hero && value.ControlOwned)
			{
				return HeroController.ControlVersion == value.ControlVersion;
			}
			return false;
		}
		return true;
	}

	internal IDisposable? Cancel(NPCControlBase npc)
	{
		if (!active.TryGetValue(npc, out Ticket value) || !Current(value, cleanup: true))
		{
			return null;
		}
		return new Cancellation(value);
	}

	internal bool BeforeDisable(NPCControlBase npc)
	{
		using IDisposable disposable = Cancel(npc);
		if (disposable == null)
		{
			return false;
		}
		engine.Cancel(npc);
		return true;
	}

	private void Finish(Ticket t)
	{
		if (t.Finished || !Current(t, cleanup: true) || Move.Get(t.Npc) != null)
		{
			return;
		}
		t.Finished = true;
		Waiting.Set(t.Npc, value: false);
		s.InteractionRouting.ApproachCompleted(t.Request, t.Npc);
		RoutineErrors routineErrors = default;
		HeroController hero = t.Player.Hero;
		bool flag = t.ControlOwned && HeroController.ControlVersion == t.ControlVersion;
		bool flag2 = !t.Player.Down && !t.Player.WaitingForExit && !hero.cState.dead && !engine.Locked(hero);
		InteractableBase interactableBase = engine.Blocker();
		bool flag3 = (object)interactableBase == t.Npc;
		if (flag3)
		{
			try
			{
				engine.SetBlocker(null);
			}
			catch (Exception error)
			{
				routineErrors.Add(error);
			}
		}
		if ((flag & flag2) && (flag3 || (object)interactableBase == null) && Current(t, cleanup: true))
		{
			if (t.AnimationOwned && hero.AnimationControlVersion == t.AnimationVersion)
			{
				try
				{
					engine.Start(hero, t.AnimationVersion);
				}
				catch (Exception error2)
				{
					routineErrors.Add(error2);
				}
			}
			if (t.WalkingOwned && (!t.AnimationOwned || hero.AnimationControlVersion == t.AnimationVersion) && Current(t, cleanup: true) && HeroController.ControlVersion == t.ControlVersion && !engine.Locked(hero))
			{
				try
				{
					engine.Walk(hero, t.PreviousWalking);
				}
				catch (Exception error3)
				{
					routineErrors.Add(error3);
				}
			}
			if (Current(t, cleanup: true) && HeroController.ControlVersion == t.ControlVersion && !engine.Locked(hero) && !t.Player.Down && !t.Player.WaitingForExit && !hero.cState.dead && (hero.controlReqlinquished || !s.Input.acceptingInput))
			{
				try
				{
					engine.Regain(hero);
				}
				catch (Exception error4)
				{
					routineErrors.Add(error4);
				}
			}
		}
		if (Current(t, cleanup: true))
		{
			try
			{
				engine.Show(t.Npc);
			}
			catch (Exception error5)
			{
				routineErrors.Add(error5);
			}
		}
		if (active.TryGetValue(t.Npc, out Ticket value) && value == t)
		{
			active.Remove(t.Npc);
		}
		routineErrors.Throw("NPC approach cancellation cleanup failed.");
	}

	internal void Retire(PlayerSlot p)
	{
		RoutineErrors routineErrors = default;
		Ticket[] array = active.Values.ToArray();
		foreach (Ticket ticket in array)
		{
			if (ticket.Player != p)
			{
				continue;
			}
			try
			{
				using IDisposable disposable = Cancel(ticket.Npc);
				if (disposable != null)
				{
					engine.Cancel(ticket.Npc);
				}
			}
			catch (Exception error)
			{
				routineErrors.Add(error);
			}
			finally
			{
				if (active.TryGetValue(ticket.Npc, out Ticket value) && value == ticket)
				{
					active.Remove(ticket.Npc);
				}
			}
		}
		routineErrors.Throw("NPC approach retirement failed.");
	}

	internal void Clear()
	{
		RoutineErrors routineErrors = default;
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot p in slots)
		{
			try
			{
				Retire(p);
			}
			catch (Exception error)
			{
				routineErrors.Add(error);
			}
		}
		routineErrors.Throw("NPC approach clear failed.");
	}
}
