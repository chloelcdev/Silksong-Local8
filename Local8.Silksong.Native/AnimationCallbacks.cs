using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;

namespace Local8.Silksong.Native;

internal static class AnimationCallbacks
{
	internal sealed class Fields
	{
		internal readonly FieldInfo Sprite;

		internal readonly FieldInfo? Clip;

		internal Fields(Type type)
		{
			Sprite = FieldAccess.Field(type, "_sprite");
			Clip = type.GetField("expectedClip", BindingFlags.Instance | BindingFlags.NonPublic);
		}
	}

	internal sealed class Run
	{
		internal readonly LocalSession Session;

		internal readonly PlayerSlot Player;

		internal readonly FsmStateAction Action;

		internal readonly Fsm Fsm;

		internal readonly FsmState State;

		internal readonly object Entry;

		private readonly ActorPreparation identity;

		private readonly Fields fields;

		private bool active = true;

		private bool reported;

		private tk2dSpriteAnimator? sprite;

		private tk2dSpriteAnimationClip? clip;

		private Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip>? complete;

		private Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip, int>? trigger;

		private Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip>? nativeComplete;

		private Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip, int>? nativeTrigger;

		private bool Current
		{
			get
			{
				if (active && Session.Bound && LocalSession.Active == Session && identity.Current && runs.TryGetValue(Action, out Run value) && value == this && WeakWalkGraph.Permitted(Fsm) && Action.Fsm == Fsm && Action.State == State && Fsm.ActiveState == State)
				{
					return OwnerCurrent;
				}
				return false;
			}
		}

		private bool OwnerCurrent
		{
			get
			{
				if (!ActorFsmOwnership.TryOwner(Session, Fsm, out PlayerSlot player))
				{
					return (Session.Resolve(Fsm) ?? Session.InteractionRouting?.For(Fsm)) == Player;
				}
				return player == Player;
			}
		}

		internal Run(LocalSession session, PlayerSlot player, FsmStateAction action, Fields fields, object entry)
		{
			Session = session;
			Player = player;
			Action = action;
			Fsm = action.Fsm;
			State = action.State;
			this.fields = fields;
			Entry = entry;
			identity = new ActorPreparation(session, player);
		}

		private bool Accept(tk2dSpriteAnimator source, tk2dSpriteAnimationClip animation)
		{
			int num;
			if (Current && (object)source == sprite)
			{
				if (!(fields.Clip == null))
				{
					num = ((clip == animation) ? 1 : 0);
					if (num == 0)
					{
						goto IL_0036;
					}
				}
				else
				{
					num = 1;
				}
				goto IL_0050;
			}
			num = 0;
			goto IL_0036;
			IL_0050:
			return (byte)num != 0;
			IL_0036:
			if (!reported)
			{
				reported = true;
				Trace("discarded retired/mismatched callback");
			}
			goto IL_0050;
		}

		private void Capture()
		{
			sprite = (tk2dSpriteAnimator)fields.Sprite.GetValue(Action);
			clip = (tk2dSpriteAnimationClip)(fields.Clip?.GetValue(Action));
		}

		internal Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip> Complete(Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip> callback)
		{
			nativeComplete = callback;
			Capture();
			return complete = (tk2dSpriteAnimator source, tk2dSpriteAnimationClip animation) =>
			{
				if (!Accept(source, animation))
				{
					return;
				}
				try
				{
					using (Session.Context.Enter(Player))
					{
						using (FsmOrigins.Enter(State, Action, "animation-complete"))
						{
							Trace("complete");
							callback(source, animation);
						}
					}
				}
				catch
				{
					Retire();
					throw;
				}
			};
		}

		internal Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip, int> Trigger(Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip, int> callback)
		{
			nativeTrigger = callback;
			Capture();
			return trigger = (tk2dSpriteAnimator source, tk2dSpriteAnimationClip animation, int frame) =>
			{
				if (!Accept(source, animation))
				{
					return;
				}
				try
				{
					using (Session.Context.Enter(Player))
					{
						using (FsmOrigins.Enter(State, Action, "animation-event"))
						{
							callback(source, animation, frame);
						}
					}
				}
				catch
				{
					Retire();
					throw;
				}
			};
		}

		internal void Retire()
		{
			if (active)
			{
				active = false;
				if ((object)sprite != null)
				{
					tk2dSpriteAnimator? tk2dSpriteAnimator2 = sprite;
					tk2dSpriteAnimator2.AnimationCompleted = (Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip>)Delegate.Remove(tk2dSpriteAnimator2.AnimationCompleted, complete);
					tk2dSpriteAnimator? tk2dSpriteAnimator3 = sprite;
					tk2dSpriteAnimator3.AnimationEventTriggered = (Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip, int>)Delegate.Remove(tk2dSpriteAnimator3.AnimationEventTriggered, trigger);
				}
				if (sessions.TryGetValue(Session, out HashSet<Run> value))
				{
					value.Remove(this);
				}
				if (states.TryGetValue(State, out HashSet<Run> value2))
				{
					value2.Remove(this);
				}
			}
		}

		internal bool Replay(tk2dSpriteAnimator source)
		{
			if (!Current || (object)sprite != source)
			{
				return false;
			}
			Run run = Begin(Session, Action, newEntry: false);
			if (run == null)
			{
				return false;
			}
			if (nativeTrigger != null)
			{
				source.AnimationEventTriggered = (Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip, int>)Delegate.Combine(source.AnimationEventTriggered, run.Trigger(nativeTrigger));
			}
			if (nativeComplete != null)
			{
				source.AnimationCompleted = (Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip>)Delegate.Combine(source.AnimationCompleted, run.Complete(nativeComplete));
			}
			run.Trace("replay");
			return true;
		}

		internal void Trace(string phase)
		{
			Session.Trace?.Record("animation-callback", phase + " fsm=" + Fsm.Name + " state=" + State.Name + " action=" + Action.GetType().Name + " clip=" + (clip?.name ?? "watch") + " generation=" + Player.Handle.Generation, Player.Index + 1);
		}
	}

	internal static readonly Type[] Types = new Type[6]
	{
		typeof(Tk2dPlayAnimationWithEvents),
		typeof(Tk2dPlayAnimationWithEventsV2),
		typeof(Tk2dPlayAnimationWithEventsV3),
		typeof(Tk2dWatchAnimationEvents),
		typeof(Tk2dWatchAnimationEventsV2),
		typeof(Tk2dWatchAnimationEventsV3)
	};

	private static readonly Dictionary<Type, Fields> fields = MakeFields();

	private static readonly ConditionalWeakTable<FsmStateAction, Run> runs = new ConditionalWeakTable<FsmStateAction, Run>();

	private static readonly ConditionalWeakTable<LocalSession, HashSet<Run>> sessions = new ConditionalWeakTable<LocalSession, HashSet<Run>>();

	private static readonly ConditionalWeakTable<FsmState, HashSet<Run>> states = new ConditionalWeakTable<FsmState, HashSet<Run>>();

	private static Dictionary<Type, Fields> MakeFields()
	{
		Dictionary<Type, Fields> dictionary = new Dictionary<Type, Fields>();
		Type[] types = Types;
		foreach (Type type in types)
		{
			dictionary.Add(type, new Fields(type));
		}
		return dictionary;
	}

	internal static Run? Begin(LocalSession session, FsmStateAction action, bool newEntry)
	{
		runs.TryGetValue(action, out Run value);
		object entry = ((!newEntry && value != null) ? value.Entry : new object());
		value?.Retire();
		if (!session.Bound || action.Fsm == null || action.State == null || !fields.TryGetValue(action.GetType(), out Fields value2))
		{
			return null;
		}
		SceneHeroBindings.Discover(session, action.Fsm);
		if (ActorFsmOwnership.TryOwner(session, action.Fsm, out PlayerSlot player) && player == null)
		{
			return null;
		}
		if (player == null)
		{
			player = session.Resolve(action.Fsm) ?? session.InteractionRouting?.For(action.Fsm);
		}
		if (player == null)
		{
			return null;
		}
		Run run = new Run(session, player, action, value2, entry);
		runs.Remove(action);
		runs.Add(action, run);
		sessions.GetOrCreateValue(session).Add(run);
		states.GetOrCreateValue(action.State).Add(run);
		return run;
	}

	internal static Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip> OwnComplete(Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip> callback, FsmStateAction action)
	{
		LocalSession? active = LocalSession.Active;
		if (active == null || !active.Bound || !runs.TryGetValue(action, out Run value))
		{
			return callback;
		}
		return value.Complete(callback);
	}

	internal static Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip, int> OwnEvent(Action<tk2dSpriteAnimator, tk2dSpriteAnimationClip, int> callback, FsmStateAction action)
	{
		LocalSession? active = LocalSession.Active;
		if (active == null || !active.Bound || !runs.TryGetValue(action, out Run value))
		{
			return callback;
		}
		return value.Trigger(callback);
	}

	internal static bool Replay(FsmStateAction action, tk2dSpriteAnimator source)
	{
		if (runs.TryGetValue(action, out Run value))
		{
			return value.Replay(source);
		}
		return true;
	}

	internal static void Retire(FsmStateAction action)
	{
		if (runs.TryGetValue(action, out Run value))
		{
			value.Retire();
		}
	}

	internal static void Failed(Run? run)
	{
		if (run != null && runs.TryGetValue(run.Action, out Run value) && value.Entry == run.Entry)
		{
			value.Retire();
		}
	}

	internal static void RetireState(FsmState state)
	{
		if (!states.TryGetValue(state, out HashSet<Run> value))
		{
			return;
		}
		foreach (Run item in new List<Run>(value))
		{
			item.Retire();
		}
	}

	internal static void WorldChanged(LocalSession session)
	{
		if (!sessions.TryGetValue(session, out HashSet<Run> value))
		{
			return;
		}
		foreach (Run item in new List<Run>(value))
		{
			item.Retire();
		}
	}
}
