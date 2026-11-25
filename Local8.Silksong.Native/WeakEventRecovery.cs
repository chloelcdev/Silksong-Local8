using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal static class WeakEventRecovery
{
	private sealed class Lease
	{
		internal readonly PlayerSlot Player;

		internal readonly ActorPreparation Identity;

		internal int Expected;

		internal int Version;

		internal int AnimationVersion;

		internal bool Pending;

		internal bool Confirmed;

		internal bool AnimationOwned;

		internal string Last = "";

		internal Lease(LocalSession s, PlayerSlot p)
		{
			Player = p;
			Identity = new ActorPreparation(s, p);
		}
	}

	private sealed class Event
	{
		internal readonly Fsm Root;

		internal readonly long Serial;

		internal readonly List<Lease> Leases = new List<Lease>();

		internal bool Ended;

		internal double Clock;

		internal double Deadline;

		internal double Next;

		internal SharedWeakness.Run? Cohort;

		internal FsmState? Observed;

		internal SendEventToRegister? Footer;

		internal Event(Fsm root, long serial)
		{
			Root = root;
			Serial = serial;
		}
	}

	private sealed class World
	{
		internal WeakRecoveryBackend Engine = new WeakRecoveryBackend();

		internal long Serial;

		internal readonly Dictionary<Fsm, Event> Active = new Dictionary<Fsm, Event>(ReferenceComparer<Fsm>.Instance);

		internal readonly List<Event> Events = new List<Event>();
	}

	private static readonly ConditionalWeakTable<LocalSession, World> worlds = new ConditionalWeakTable<LocalSession, World>();

	[ThreadStatic]
	private static bool repairing;

	internal static bool Repairing => repairing;

	internal static void UseBackend(LocalSession s, WeakRecoveryBackend engine)
	{
		worlds.GetOrCreateValue(s).Engine = engine;
	}

	private static int Version(LocalSession s, World w, PlayerSlot p)
	{
		using (s.Context.Enter(p))
		{
			return w.Engine.Version(p);
		}
	}

	private static void Trace(LocalSession s, Event e, string detail, PlayerSlot? p = null)
	{
		s.Trace?.Record("weak-recovery", "EVENT_RECOVERY activation=" + e.Serial + " root=" + ActorFsmOwnership.Id(e.Root) + " " + detail, (p != null) ? (p.Index + 1) : 0);
	}

	internal static void BeforeControl(LocalSession s, HeroController hero, string method, Fsm? source)
	{
		if (repairing || !s.Bound || !SharedWeakness.RequestedParty(s) || !method.StartsWith("RelinquishControl", StringComparison.Ordinal))
		{
			return;
		}
		Fsm fsm = SceneHeroBindings.WeakRoot(source);
		if (fsm == null || !ActorFsmOwnership.TryOwner(s, fsm, out PlayerSlot player) || player == null)
		{
			return;
		}
		World orCreateValue = worlds.GetOrCreateValue(s);
		PlayerSlot p = orCreateValue.Engine.Resolve(hero);
		if (p == null || !s.IsCurrent(p) || !orCreateValue.Engine.Available(p))
		{
			return;
		}
		if (!orCreateValue.Active.TryGetValue(fsm, out Event value) || value.Ended)
		{
			value = new Event(fsm, ++orCreateValue.Serial);
			orCreateValue.Active[fsm] = value;
			orCreateValue.Events.Add(value);
		}
		Lease lease = value.Leases.Find((Lease x) => x.Player == p && x.Identity.Current);
		int num = Version(s, orCreateValue, p);
		if (hero.controlReqlinquished && (lease == null || !lease.Confirmed || lease.Version != num))
		{
			Trace(s, value, "take not owned: prior native restriction", p);
			return;
		}
		if (lease == null)
		{
			lease = new Lease(s, p);
			value.Leases.Add(lease);
		}
		lease.Expected = num + 1;
		lease.Pending = true;
	}

	private static string? Method(FsmStateAction action)
	{
		if (!(action is CallMethodProper { behaviour: var behaviour } callMethodProper))
		{
			if (action is SendMessage { functionCall: var functionCall })
			{
				return functionCall?.FunctionName;
			}
			if (action is HeroControllerMethods heroControllerMethods)
			{
				return heroControllerMethods.method.ToString();
			}
		}
		else if (behaviour?.Value == "HeroController")
		{
			return callMethodProper.methodName?.Value;
		}
		return null;
	}

	internal static void AfterControl(LocalSession s, HeroController hero, string method, FsmStateAction? action)
	{
		if (repairing || !s.Bound || action?.Fsm == null || !worlds.TryGetValue(s, out World value))
		{
			return;
		}
		Fsm fsm = SceneHeroBindings.WeakRoot(action.Fsm);
		if (fsm == null || !value.Active.TryGetValue(fsm, out Event value2))
		{
			return;
		}
		PlayerSlot p = value.Engine.Resolve(hero);
		if (p == null || !s.IsCurrent(p))
		{
			return;
		}
		Lease lease = value2.Leases.Find((Lease x) => x.Player == p && x.Identity.Current);
		if (lease == null)
		{
			return;
		}
		int num = Version(s, value, p);
		if (method.StartsWith("RelinquishControl", StringComparison.Ordinal))
		{
			if (lease.Pending && num == lease.Expected && hero.controlReqlinquished)
			{
				lease.Pending = false;
				lease.Confirmed = true;
				lease.Version = num;
				Trace(s, value2, "owned native take version=" + num, p);
			}
		}
		else
		{
			if (method != "RegainControl" || value2.Ended || hero.controlReqlinquished || !lease.Confirmed || lease.Version != num || action.Fsm != fsm || fsm.ActiveState != action.State || Method(action) != "RegainControl")
			{
				return;
			}
			object obj = SceneHeroBindings.AnimationTarget(action);
			if (action is HeroControllerMethods)
			{
				if (!ActorFsmOwnership.TryOwner(s, fsm, out PlayerSlot player) || player != p)
				{
					return;
				}
			}
			else if (obj == null || value.Engine.Target(obj) != p)
			{
				return;
			}
			value2.Cohort = SharedWeakness.RecoveryStamp(s, fsm);
			value2.Deadline = value2.Cohort?.RecoveryWindow() ?? 0.5;
			value2.Ended = true;
			SharedWeakness.RecoveryEnd(s, value2.Cohort);
			Trace(s, value2, "native end proven receiver=P" + (p.Index + 1) + " presentationWindow=" + value2.Deadline, p);
		}
	}

	internal static SendEventToRegister? Handoff(FsmState? state)
	{
		if (state == null)
		{
			return null;
		}
		bool flag = Array.Exists(state.Fsm?.GlobalTransitions ?? Array.Empty<FsmTransition>(), (FsmTransition edge) => edge?.FsmEvent?.Name == "WOUND WALK END" && edge.ToState == state.Name);
		if (!flag && state.Name != "End")
		{
			return null;
		}
		bool flag2 = false;
		SendEventToRegister sendEventToRegister = null;
		FsmStateAction[] array = state.Actions ?? Array.Empty<FsmStateAction>();
		foreach (FsmStateAction fsmStateAction in array)
		{
			if (!fsmStateAction.Enabled)
			{
				continue;
			}
			if (sendEventToRegister != null)
			{
				return null;
			}
			if (fsmStateAction is HutongGames.PlayMaker.Actions.SetPlayerDataBool)
			{
				flag2 = true;
				continue;
			}
			if (fsmStateAction is SendEventToRegister sendEventToRegister2)
			{
				sendEventToRegister = sendEventToRegister2;
				continue;
			}
			return null;
		}
		if (!(flag2 | flag) || string.IsNullOrEmpty(sendEventToRegister?.eventName?.Value))
		{
			return null;
		}
		return sendEventToRegister;
	}

	internal static Action? BeforeSignal(LocalSession s, SendEventToRegister signal)
	{
		Fsm root = signal.Fsm;
		if (root == null || !worlds.TryGetValue(s, out World w) || !w.Active.TryGetValue(root, out Event e) || e.Ended || root.ActiveState != signal.State || Handoff(signal.State) != signal)
		{
			return null;
		}
		SharedWeakness.Run cohort = SharedWeakness.RecoveryStamp(s, root);
		return () =>
		{
			if (w.Active.TryGetValue(root, out Event value) && value == e)
			{
				FinishHandoff(s, e, cohort, "native story signal");
			}
		};
	}

	private static void FinishHandoff(LocalSession s, Event e, SharedWeakness.Run? cohort, string reason)
	{
		if (!e.Ended)
		{
			e.Ended = true;
			e.Cohort = cohort;
			e.Deadline = 0.0;
			SharedWeakness.RecoveryClose(s, cohort);
			Trace(s, e, "handoff completed: " + reason);
		}
	}

	internal static Action? BeforeAnimationStop(LocalSession s, HeroController hero, Fsm? source)
	{
		if (source == null || !s.Bound || !SharedWeakness.RequestedParty(s))
		{
			return null;
		}
		Fsm fsm = SceneHeroBindings.WeakRoot(source);
		if (fsm == null || !ActorFsmOwnership.TryOwner(s, fsm, out PlayerSlot player) || player == null)
		{
			return null;
		}
		World w = worlds.GetOrCreateValue(s);
		PlayerSlot p = w.Engine.Resolve(hero);
		if (p == null || player != p || !w.Engine.Available(p))
		{
			return null;
		}
		if (!w.Active.TryGetValue(fsm, out Event e) || e.Ended)
		{
			e = new Event(fsm, ++w.Serial);
			w.Active[fsm] = e;
			w.Events.Add(e);
		}
		Lease lease = e.Leases.Find((Lease x) => x.Player == p && x.Identity.Current);
		int before = hero.AnimationControlVersion;
		if (!w.Engine.Animating(p) && (lease == null || !lease.AnimationOwned || lease.AnimationVersion != before))
		{
			return null;
		}
		if (lease == null)
		{
			lease = new Lease(s, p);
			e.Leases.Add(lease);
		}
		return () =>
		{
			if (!e.Ended && lease.Identity.Current && hero.AnimationControlVersion == before + 1 && !w.Engine.Animating(p))
			{
				lease.AnimationVersion = hero.AnimationControlVersion;
				lease.AnimationOwned = true;
			}
		};
	}

	internal static void Tick(LocalSession s, double delta, bool advancing)
	{
		if (!worlds.TryGetValue(s, out World value))
		{
			return;
		}
		for (int num = value.Events.Count - 1; num >= 0; num--)
		{
			Event obj = value.Events[num];
			if (!s.Bound || LocalSession.Active != s)
			{
				Remove(value, obj, num);
				continue;
			}
			if (!obj.Ended)
			{
				if (!value.Engine.SourceAlive(obj.Root))
				{
					FinishHandoff(s, obj, SharedWeakness.RecoveryStamp(s, obj.Root), "source disabled");
				}
				else
				{
					FsmState activeState = obj.Root.ActiveState;
					if (obj.Observed != activeState)
					{
						obj.Observed = activeState;
						obj.Footer = Handoff(activeState);
					}
					SendEventToRegister? footer = obj.Footer;
					if (footer == null || !footer.Finished)
					{
						continue;
					}
					FinishHandoff(s, obj, SharedWeakness.RecoveryStamp(s, obj.Root), "completed native footer");
				}
			}
			if (advancing && delta > 0.0 && !double.IsNaN(delta) && !double.IsInfinity(delta))
			{
				obj.Clock += Math.Min(delta, 0.1);
			}
			if (!advancing)
			{
				continue;
			}
			if (SharedWeakness.RecoveryPending(s, obj.Cohort))
			{
				if (obj.Clock < obj.Deadline)
				{
					continue;
				}
				Trace(s, obj, "presentation callback deadline after proven native end; releasing own cohort");
				SharedWeakness.RecoveryClose(s, obj.Cohort);
			}
			if (obj.Clock < obj.Next)
			{
				continue;
			}
			obj.Next = obj.Clock + 0.25;
			for (int num2 = obj.Leases.Count - 1; num2 >= 0; num2--)
			{
				Lease lease = obj.Leases[num2];
				PlayerSlot player = lease.Player;
				if (!lease.Identity.Current || !value.Engine.Available(player) || !lease.Confirmed || Version(s, value, player) != lease.Version)
				{
					Trace(s, obj, "retired or superseded control lease; no repair", player);
					obj.Leases.RemoveAt(num2);
				}
				else
				{
					using (s.Context.Enter(player))
					{
						bool flag = lease.AnimationOwned && lease.AnimationVersion == player.Hero.AnimationControlVersion && !value.Engine.Animating(player);
						if (!player.Hero.controlReqlinquished && !flag)
						{
							obj.Leases.RemoveAt(num2);
						}
						else if (!value.Engine.CanRestore(player))
						{
							if (lease.Last != "deferred")
							{
								lease.Last = "deferred";
								Trace(s, obj, "repair deferred: foreign restriction", player);
							}
						}
						else
						{
							repairing = true;
							try
							{
								if (player.Hero.controlReqlinquished)
								{
									Trace(s, obj, "repair native control version=" + lease.Version, player);
									value.Engine.Regain(player);
								}
								if ((!player.Hero.controlReqlinquished & flag) && lease.Identity.Current && value.Engine.Version(player) == lease.Version && player.Hero.AnimationControlVersion == lease.AnimationVersion && !value.Engine.AnimationLocked(player))
								{
									value.Engine.ResumeAnimation(player, lease.AnimationVersion);
								}
							}
							finally
							{
								repairing = false;
							}
							if (!player.Hero.controlReqlinquished && (!flag || lease.AnimationVersion != player.Hero.AnimationControlVersion || value.Engine.Animating(player)))
							{
								Trace(s, obj, "repair completed", player);
								obj.Leases.RemoveAt(num2);
							}
						}
					}
				}
			}
			if (obj.Leases.Count == 0)
			{
				Remove(value, obj, num);
			}
		}
	}

	private static void Remove(World w, Event e, int index)
	{
		w.Events.RemoveAt(index);
		if (w.Active.TryGetValue(e.Root, out Event value) && value == e)
		{
			w.Active.Remove(e.Root);
		}
	}

	internal static string Describe(LocalSession s)
	{
		if (!worlds.TryGetValue(s, out World value) || value.Events.Count == 0)
		{
			return "eventRecovery=none";
		}
		List<string> list = new List<string>();
		foreach (Event @event in value.Events)
		{
			string text = "eventRecovery=" + @event.Serial + " root=" + ActorFsmOwnership.Id(@event.Root) + " ended=" + @event.Ended + " clock=" + @event.Clock + " deadline=" + @event.Deadline + " cohortPending=" + SharedWeakness.RecoveryPending(s, @event.Cohort);
			foreach (Lease lease in @event.Leases)
			{
				text = text + " P" + (lease.Player.Index + 1) + "[current=" + lease.Identity.Current + " pending=" + lease.Pending + " confirmed=" + lease.Confirmed + " expected=" + lease.Expected + " version=" + lease.Version + " last=" + lease.Last + "]";
			}
			list.Add(text);
		}
		return string.Join(";", list);
	}

	internal static void Clear(LocalSession s)
	{
		if (worlds.TryGetValue(s, out World value))
		{
			value.Active.Clear();
			value.Events.Clear();
		}
	}
}
