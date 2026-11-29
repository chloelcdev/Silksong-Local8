using System;
using System.Runtime.CompilerServices;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;

namespace Local8.Silksong.Native;

internal static class NativeControlOwners
{
	private sealed class Binding
	{
		internal readonly LocalSession Session;

		internal readonly PlayerSlot Player;

		internal readonly ActorPreparation Identity;

		internal Binding(LocalSession session, PlayerSlot player)
		{
			Session = session;
			Player = player;
			Identity = new ActorPreparation(session, player);
		}
	}

	private static readonly ConditionalWeakTable<Fsm, Binding> owners = new ConditionalWeakTable<Fsm, Binding>();

	internal static void CaptureCurrent(LocalSession session, PlayerSlot receiver, string method, Func<object?, PlayerSlot?>? resolve = null)
	{
		Capture(session, receiver, method, FsmOrigins.ExecutingAction, resolve);
	}

	internal static bool TryOwner(LocalSession session, Fsm? fsm, out PlayerSlot? player)
	{
		player = null;
		int num = 0;
		while (fsm != null && num < 64)
		{
			if (owners.TryGetValue(fsm, out Binding value))
			{
				if (session == value.Session && value.Identity.Current)
				{
					player = value.Player;
				}
				return true;
			}
			num++;
			fsm = fsm.Host;
		}
		return false;
	}

	internal static void Capture(LocalSession session, PlayerSlot receiver, string method, FsmStateAction? action, Func<object?, PlayerSlot?>? resolve = null)
	{
		if (SequenceMirror.Replaying || ShadowScripts.Driving)
		{
			// A follower repeating the script's action must not re-home the script onto the follower.
			return;
		}
		Fsm fsm = default;
		int num;
		if (session.Bound && session.IsCurrent(receiver))
		{
			fsm = action?.Fsm;
			num = ((fsm == null) ? 1 : 0);
		}
		else
		{
			num = 1;
		}
		bool flag = (byte)num != 0;
		if (!flag)
		{
			bool flag2;
			switch (method)
			{
			case "RelinquishControl":
			case "RelinquishControlNotVelocity":
			case "RegainControl":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = !flag2;
		}
		if (flag)
		{
			return;
		}
		SceneScriptHolds.Note(session, receiver, fsm, method);
		string before = ActorFsmOwnership.Describe(session, fsm);
		if (action.State == null || fsm.ActiveState != action.State)
		{
			Report("inactive-action");
			return;
		}
		if (!((action is CallMethodProper { behaviour: var behaviour } callMethodProper) ? (behaviour?.Value == "HeroController" && callMethodProper.methodName?.Value == method) : (action is SendMessage { functionCall: var functionCall } && functionCall?.FunctionName == method)))
		{
			Report("not-explicit-call");
			return;
		}
		object obj = SceneHeroBindings.AnimationTarget(action);
		if (obj == null)
		{
			Report("no-explicit-target");
			return;
		}
		if (((resolve == null) ? session.Resolve(obj) : resolve(obj)) != receiver)
		{
			Report("target-receiver-mismatch");
			return;
		}
		Fsm fsm2 = fsm;
		int num2 = 0;
		while (fsm2 != null && num2 < 64)
		{
			if (session.InteractionRouting.HasBinding(fsm2))
			{
				Report("interaction-registration");
				return;
			}
			num2++;
			fsm2 = fsm2.Host;
		}
		if (!ActorFsmOwnership.ReconcileReceiver(session, fsm, receiver, out string reason))
		{
			Report(reason);
			return;
		}
		if (owners.TryGetValue(fsm, out Binding value) && value.Session == session && value.Player == receiver && value.Identity.Current)
		{
			Report(reason + "/unchanged");
			return;
		}
		owners.Remove(fsm);
		owners.Add(fsm, new Binding(session, receiver));
		Report(reason);
		session.Trace?.ControlOwner(fsm, receiver, method, action.GetType().Name);
		void Report(string result)
		{
			session.Trace?.ControlDecision(session, fsm, receiver, method, action, result, before);
		}
	}
}
