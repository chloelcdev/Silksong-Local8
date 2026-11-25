using System;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;

namespace Local8.Silksong.Native;

internal static class FsmOrigins
{
	internal readonly struct Lease : IDisposable
	{
		private readonly FsmState? state;

		private readonly FsmStateAction? action;

		private readonly string? phase;

		internal Lease(FsmState? next, FsmStateAction? nextAction, string nextPhase)
		{
			state = State;
			action = Action;
			phase = Phase;
			State = next;
			Action = nextAction;
			Phase = nextPhase;
		}

		public void Dispose()
		{
			State = state;
			Action = action;
			Phase = phase;
		}
	}

	[ThreadStatic]
	internal static FsmState? State;

	[ThreadStatic]
	internal static FsmStateAction? Action;

	[ThreadStatic]
	internal static string? Phase;

	internal static FsmStateAction? ExecutingAction => Action ?? State?.ActiveAction ?? FsmExecutionStack.ExecutingAction;

	internal static Fsm? ExecutingMachine => ExecutingAction?.Fsm ?? State?.Fsm ?? FsmExecutionStack.ExecutingFsm;

	internal static string ActionOrigin
	{
		get
		{
			if (Action == null)
			{
				if (State?.ActiveAction == null)
				{
					return "native-execution-stack";
				}
				return "state-active-action";
			}
			return "action-scope";
		}
	}

	internal static Lease Enter(FsmState? state, FsmStateAction? action, string phase)
	{
		return new Lease(state, action, phase);
	}

	internal static string Describe()
	{
		FsmStateAction executingAction = ExecutingAction;
		Fsm fsm = executingAction?.Fsm ?? State?.Fsm ?? FsmExecutionStack.ExecutingFsm;
		return "fsm=" + (fsm?.Name ?? "none") + " object=" + (fsm?.GameObjectName ?? "none") + " state=" + (State?.Name ?? executingAction?.State?.Name ?? fsm?.ActiveStateName ?? "none") + " phase=" + (Phase ?? "native") + " action=" + (executingAction?.GetType().FullName ?? "none") + ((executingAction is HeroControllerMethods heroControllerMethods) ? (" method=" + heroControllerMethods.method) : "");
	}
}
