using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using Local8.Silksong.Diagnostics;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class WeakWalkGraph
{
	private sealed class Permission
	{
		internal readonly Func<bool> Current;

		internal bool Closed;

		internal bool FailureReported;

		internal Permission(Func<bool> current)
		{
			Current = current;
		}
	}

	private sealed class Walker : IWeakWalker
	{
		private readonly LocalSession session;

		private readonly PlayerSlot player;

		private readonly Permission permission;

		private bool closed;

		public Fsm Machine { get; }

		internal Walker(LocalSession session, PlayerSlot player, Fsm machine, Permission permission)
		{
			this.session = session;
			this.player = player;
			Machine = machine;
			this.permission = permission;
		}

		public void Update()
		{
			if (!closed)
			{
				Machine.Update();
			}
		}

		public void FixedUpdate()
		{
			if (!closed)
			{
				Machine.FixedUpdate();
			}
		}

		public void Stop(bool ownsMotion)
		{
			if (closed)
			{
				return;
			}
			closed = true;
			permission.Closed = true;
			if (!ownsMotion)
			{
				FsmState[] states = Machine.States;
				for (int i = 0; i < states.Length; i++)
				{
					FsmStateAction[] actions = states[i].Actions;
					foreach (FsmStateAction fsmStateAction in actions)
					{
						if (fsmStateAction is UmbrellaMotionX)
						{
							FieldAccess.Field(typeof(UmbrellaMotionX), "windObject").SetValue(fsmStateAction, null);
						}
					}
				}
			}
			ActorFsmOwnership.Bind(session, player, Machine);
			FsmState activeState = Machine.ActiveState;
			RoutineErrors routineErrors = default;
			try
			{
				Machine.OnDisable();
			}
			catch (Exception error)
			{
				routineErrors.Add(error);
			}
			if (activeState != null)
			{
				try
				{
					AnimationCallbacks.RetireState(activeState);
				}
				catch (Exception error2)
				{
					routineErrors.Add(error2);
				}
			}
			try
			{
				Machine.OnDestroy();
			}
			catch (Exception error3)
			{
				routineErrors.Add(error3);
			}
			routineErrors.Throw("Native weak graph cleanup failed.");
		}
	}

	private static readonly ConditionalWeakTable<Fsm, Permission> permissions = new ConditionalWeakTable<Fsm, Permission>();

	private static readonly HashSet<Type> actions = new HashSet<Type>
	{
		typeof(ListenForLeft),
		typeof(ListenForRight),
		typeof(ListenForJump),
		typeof(ListenForAttack),
		typeof(SetVelocity2d),
		typeof(SetVelocityByScale),
		typeof(GetVelocity2d),
		typeof(FloatCompare),
		typeof(SendEventByScale),
		typeof(UmbrellaMotionX),
		typeof(CheckIsCharacterGrounded),
		typeof(Wait),
		typeof(Tk2dPlayAnimation),
		typeof(Tk2dPlayFrame),
		typeof(Tk2dPlayAnimationWithEvents),
		typeof(Tk2dPlayAnimationWithEventsV2),
		typeof(Tk2dPlayAnimationWithEventsV3)
	};

	private static readonly HashSet<string> clips = new HashSet<string>(StringComparer.Ordinal) { "Weak Walk", "Weak Walk Idle", "Weak Idle", "Weak Walk To Idle", "TurnWalk", "Weak TryAttack", "Weak TryJumpAntic", "Airborne" };

	private readonly Dictionary<FsmState, FsmStateAction[]> states;

	private readonly Func<object?, PlayerSlot?> resolve;

	private readonly PlayerSlot owner;

	internal readonly Fsm Source;

	internal readonly FsmState Entry;

	internal static bool Permitted(Fsm machine)
	{
		if (permissions.TryGetValue(machine, out Permission value))
		{
			if (!value.Closed)
			{
				return value.Current();
			}
			return false;
		}
		return true;
	}

	internal static void ReportFailure(LocalSession? session, Fsm? machine, Exception failure)
	{
		if (session?.Trace != null && machine != null && permissions.TryGetValue(machine, out Permission value) && !value.FailureReported)
		{
			value.FailureReported = true;
			FsmStateAction executingAction = FsmOrigins.ExecutingAction;
			string text = ((executingAction is SendMessage sendMessage) ? (" functionCall=" + (sendMessage.functionCall?.FunctionName ?? "null")) : "");
			GameplayTrace? trace = session.Trace;
			string detail = "WEAK_MOTOR_FAILURE machine=" + ActorFsmOwnership.Id(machine) + " state=" + machine.ActiveStateName + " " + ActorFsmOwnership.Describe(session, machine) + " origin=" + FsmOrigins.ActionOrigin + " phase=" + FsmOrigins.Phase + " action=" + (executingAction?.GetType().FullName ?? "none") + text + " exception=" + failure;
			PlayerSlot current = session.Context.Current;
			trace.Record("shared-weakness", detail, (current != null) ? (current.Index + 1) : 0);
		}
	}

	private WeakWalkGraph(Fsm source, FsmState entry, Dictionary<FsmState, FsmStateAction[]> states, PlayerSlot owner, Func<object?, PlayerSlot?> resolve)
	{
		Source = source;
		Entry = entry;
		this.states = states;
		this.owner = owner;
		this.resolve = resolve;
	}

	internal bool Contains(FsmState? state)
	{
		if (state != null)
		{
			return states.ContainsKey(state);
		}
		return false;
	}

	private static string? Clip(FsmStateAction a)
	{
		if (!(a is Tk2dPlayAnimation { clipName: var clipName }))
		{
			if (!(a is Tk2dPlayAnimationWithEvents { clipName: var clipName2 }))
			{
				if (!(a is Tk2dPlayAnimationWithEventsV2 { clipName: var clipName3 }))
				{
					if (a is Tk2dPlayAnimationWithEventsV3 { clipName: var clipName4 })
					{
						return clipName4?.Value;
					}
					return null;
				}
				return clipName3?.Value;
			}
			return clipName2?.Value;
		}
		return clipName?.Value;
	}

	private static bool Turn(FsmStateAction a)
	{
		if (a is SendMessage { functionCall: var functionCall } sendMessage && functionCall?.FunctionName == "FlipSprite")
		{
			if (!string.IsNullOrEmpty(sendMessage.functionCall.ParameterType))
			{
				return sendMessage.functionCall.ParameterType == "None";
			}
			return true;
		}
		return false;
	}

	internal static bool MovementAction(FsmStateAction action)
	{
		if (!actions.Contains(action.GetType()))
		{
			return Turn(action);
		}
		return true;
	}

	internal static bool ControlAction(FsmStateAction action)
	{
		switch ((action is SendMessage { functionCall: var functionCall }) ? functionCall?.FunctionName : ((!(action is CallMethodProper { behaviour: var behaviour } callMethodProper) || !(behaviour?.Value == "HeroController")) ? null : callMethodProper.methodName?.Value))
		{
		case "RelinquishControl":
		case "RelinquishControlNotVelocity":
		case "RegainControl":
		case "StopAnimationControl":
		case "StartAnimationControl":
			return true;
		default:
			return false;
		}
	}

	internal static bool ListensForWalk(FsmStateAction[] actions)
	{
		if (Array.Exists(actions, (FsmStateAction a) => a.Enabled && a is ListenForLeft listenForLeft && listenForLeft.isPressed != null))
		{
			return Array.Exists(actions, (FsmStateAction a) => a.Enabled && a is ListenForRight listenForRight && listenForRight.isPressed != null);
		}
		return false;
	}

	internal static bool WalkPhase(FsmState state, bool walking)
	{
		FsmStateAction[] array = state.Actions ?? Array.Empty<FsmStateAction>();
		if (ListensForWalk(array))
		{
			return true;
		}
		FsmStateAction[] array2 = array;
		foreach (FsmStateAction fsmStateAction in array2)
		{
			if (!fsmStateAction.Enabled)
			{
				continue;
			}
			string text = Clip(fsmStateAction);
			bool flag = text == "Weak Walk";
			if (!flag)
			{
				bool flag2 = walking;
				if (flag2)
				{
					bool flag3;
					switch (text)
					{
					case "Weak Walk To Idle":
					case "Weak Walk Idle":
					case "TurnWalk":
					case "Weak TryJumpAntic":
					case "Weak TryAttack":
						flag3 = true;
						break;
					default:
						flag3 = false;
						break;
					}
					bool flag4 = flag3;
					if (!flag4)
					{
						bool flag5 = ((fsmStateAction is SendEventByScale || fsmStateAction is UmbrellaMotionX) ? true : false);
						flag4 = flag5;
					}
					flag2 = flag4;
				}
				flag = flag2;
			}
			if (flag)
			{
				return true;
			}
		}
		return false;
	}

	private static bool ActorState(FsmState state, out FsmStateAction[] kept)
	{
		List<FsmStateAction> list = new List<FsmStateAction>();
		bool result = false;
		FsmStateAction[] array = state.Actions ?? Array.Empty<FsmStateAction>();
		foreach (FsmStateAction fsmStateAction in array)
		{
			if (!fsmStateAction.Enabled)
			{
				continue;
			}
			string text = Clip(fsmStateAction);
			if (text != null && !clips.Contains(text))
			{
				kept = Array.Empty<FsmStateAction>();
				return false;
			}
			if (fsmStateAction is HeroControllerMethods || (fsmStateAction is SendMessage && !Turn(fsmStateAction)) || fsmStateAction is CallMethodProper)
			{
				kept = Array.Empty<FsmStateAction>();
				return false;
			}
			if (actions.Contains(fsmStateAction.GetType()) || Turn(fsmStateAction))
			{
				list.Add(fsmStateAction);
				if (!(fsmStateAction is Wait) && !(fsmStateAction is FloatCompare) && !(fsmStateAction is GetVelocity2d))
				{
					result = true;
				}
			}
		}
		kept = list.ToArray();
		return result;
	}

	internal static WeakWalkGraph? Discover(Fsm source, PlayerSlot owner, Func<object?, PlayerSlot?> resolve, FsmState? entered = null)
	{
		FsmState[] array = source.States ?? Array.Empty<FsmState>();
		Dictionary<FsmState, FsmStateAction[]> dictionary = new Dictionary<FsmState, FsmStateAction[]>();
		FsmState fsmState = null;
		bool flag = false;
		FsmState[] array2 = array;
		foreach (FsmState fsmState2 in array2)
		{
			if (!ActorState(fsmState2, out FsmStateAction[] kept))
			{
				continue;
			}
			dictionary.Add(fsmState2, kept);
			if (ListensForWalk(kept))
			{
				if (fsmState != null)
				{
					flag = true;
				}
				fsmState = fsmState2;
			}
		}
		if (entered != null && dictionary.TryGetValue(entered, out var value) && ListensForWalk(value))
		{
			fsmState = entered;
		}
		else if (flag)
		{
			return null;
		}
		if (fsmState == null)
		{
			return null;
		}
		Dictionary<FsmState, FsmStateAction[]> dictionary2 = new Dictionary<FsmState, FsmStateAction[]>();
		Queue<FsmState> queue = new Queue<FsmState>();
		queue.Enqueue(fsmState);
		while (queue.Count > 0)
		{
			FsmState fsmState3 = queue.Dequeue();
			if (dictionary2.ContainsKey(fsmState3) || !dictionary.TryGetValue(fsmState3, out var value2))
			{
				continue;
			}
			dictionary2.Add(fsmState3, value2);
			FsmTransition[] array3 = fsmState3.Transitions ?? Array.Empty<FsmTransition>();
			foreach (FsmTransition t in array3)
			{
				FsmState fsmState4 = array.FirstOrDefault((FsmState x) => x.Name == t.ToState);
				if (fsmState4 != null && dictionary.ContainsKey(fsmState4) && !dictionary2.ContainsKey(fsmState4))
				{
					queue.Enqueue(fsmState4);
				}
			}
		}
		if (!dictionary2.Values.Any((FsmStateAction[] a) => a.Any((FsmStateAction x) => x is SetVelocityByScale) && a.Any((FsmStateAction x) => Clip(x) == "Weak Walk")))
		{
			return null;
		}
		foreach (FsmStateAction[] value3 in dictionary2.Values)
		{
			foreach (FsmStateAction fsmStateAction in value3)
			{
				FieldInfo[] fields = fsmStateAction.GetType().GetFields(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public);
				for (int num = 0; num < fields.Length; num++)
				{
					if (fields[num].GetValue(fsmStateAction) is FsmOwnerDefault fsmOwnerDefault)
					{
						object arg = ((fsmOwnerDefault.OwnerOption == OwnerDefaultOption.UseOwner) ? source.Owner : WeakActorTargets.Stored(fsmOwnerDefault));
						if (resolve(arg) != owner)
						{
							return null;
						}
					}
				}
			}
		}
		return new WeakWalkGraph(source, fsmState, dictionary2, owner, resolve);
	}

	internal Fsm Build(Fsm machine, GameObject body)
	{
		Dictionary<string, NamedVariable> variables = new Dictionary<string, NamedVariable>(StringComparer.Ordinal);
		machine.Name = "Local8 weak movement";
		machine.Owner = owner.Hero;
		machine.ManualUpdate = true;
		machine.RestartOnEnable = true;
		machine.StartState = Entry.Name;
		machine.GlobalTransitions = Array.Empty<FsmTransition>();
		List<FsmState> list = new List<FsmState>();
		Dictionary<string, FsmEvent> dictionary = new Dictionary<string, FsmEvent>(StringComparer.Ordinal);
		foreach (KeyValuePair<FsmState, FsmStateAction[]> state in states)
		{
			FsmState fsmState = new FsmState(machine)
			{
				Name = state.Key.Name,
				IsSequence = state.Key.IsSequence
			};
			List<FsmStateAction> list2 = new List<FsmStateAction>();
			FsmStateAction[] value = state.Value;
			foreach (FsmStateAction fsmStateAction in value)
			{
				FsmStateAction fsmStateAction2 = (FsmStateAction)Activator.CreateInstance(fsmStateAction.GetType());
				FieldInfo[] fields = fsmStateAction.GetType().GetFields(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public);
				foreach (FieldInfo fieldInfo in fields)
				{
					fieldInfo.SetValue(fsmStateAction2, Copy(fieldInfo.GetValue(fsmStateAction)));
				}
				fsmStateAction2.Enabled = fsmStateAction.Enabled;
				list2.Add(fsmStateAction2);
			}
			fsmState.Actions = list2.ToArray();
			List<FsmTransition> list3 = new List<FsmTransition>();
			FsmTransition[] array = state.Key.Transitions ?? Array.Empty<FsmTransition>();
			foreach (FsmTransition t in array)
			{
				if (t.FsmEvent != null && states.Keys.Any((FsmState s) => s.Name == t.ToState))
				{
					dictionary[t.FsmEvent.Name] = t.FsmEvent;
					list3.Add(new FsmTransition
					{
						FsmEvent = t.FsmEvent,
						ToState = t.ToState
					});
				}
			}
			fsmState.Transitions = list3.ToArray();
			list.Add(fsmState);
		}
		machine.States = list.ToArray();
		machine.Events = dictionary.Values.ToArray();
		machine.Variables = new FsmVariables
		{
			FloatVariables = variables.Values.OfType<FsmFloat>().ToArray(),
			IntVariables = variables.Values.OfType<FsmInt>().ToArray(),
			BoolVariables = variables.Values.OfType<FsmBool>().ToArray(),
			StringVariables = variables.Values.OfType<FsmString>().ToArray(),
			Vector2Variables = variables.Values.OfType<FsmVector2>().ToArray(),
			Vector3Variables = variables.Values.OfType<FsmVector3>().ToArray()
		};
		return machine;
		object? Copy(object? obj)
		{
			if (obj == null)
			{
				return null;
			}
			if (obj is NamedVariable namedVariable)
			{
				if ((!(namedVariable is FsmFloat) && !(namedVariable is FsmInt) && !(namedVariable is FsmBool) && !(namedVariable is FsmString) && !(namedVariable is FsmVector2) && !(namedVariable is FsmVector3)) || 1 == 0)
				{
					throw new InvalidOperationException("Unsupported native weak variable: " + namedVariable.GetType().Name);
				}
				if (namedVariable.Name.StartsWith("global/", StringComparison.OrdinalIgnoreCase))
				{
					throw new InvalidOperationException("A weak movement action references a global variable.");
				}
				string key = namedVariable.GetType().FullName + "|" + namedVariable.Name;
				if (namedVariable.Name.Length > 0 && variables.TryGetValue(key, out NamedVariable value2))
				{
					return value2;
				}
				NamedVariable namedVariable2 = namedVariable.Copy();
				if (!(namedVariable is FsmFloat fsmFloat))
				{
					if (!(namedVariable is FsmInt fsmInt))
					{
						if (!(namedVariable is FsmBool fsmBool))
						{
							if (!(namedVariable is FsmString fsmString))
							{
								if (!(namedVariable is FsmVector2 fsmVector))
								{
									if (namedVariable is FsmVector3 fsmVector2)
									{
										((FsmVector3)namedVariable2).Value = fsmVector2.Value;
									}
								}
								else
								{
									((FsmVector2)namedVariable2).Value = fsmVector.Value;
								}
							}
							else
							{
								((FsmString)namedVariable2).Value = fsmString.Value;
							}
						}
						else
						{
							((FsmBool)namedVariable2).Value = fsmBool.Value;
						}
					}
					else
					{
						((FsmInt)namedVariable2).Value = fsmInt.Value;
					}
				}
				else
				{
					((FsmFloat)namedVariable2).Value = fsmFloat.Value;
				}
				if (namedVariable.Name.Length > 0)
				{
					variables.Add(key, namedVariable2);
				}
				return namedVariable2;
			}
			if (obj is FsmOwnerDefault fsmOwnerDefault)
			{
				object arg = ((fsmOwnerDefault.OwnerOption == OwnerDefaultOption.UseOwner) ? Source.Owner : WeakActorTargets.Stored(fsmOwnerDefault));
				if (resolve(arg) != owner)
				{
					throw new InvalidOperationException("The native weak movement target changed.");
				}
				return new FsmOwnerDefault
				{
					OwnerOption = OwnerDefaultOption.SpecifyGameObject,
					GameObject = new FsmGameObject
					{
						Value = body
					}
				};
			}
			if (obj is FsmEventTarget fsmEventTarget)
			{
				if (fsmEventTarget.target != FsmEventTarget.EventTarget.Self)
				{
					throw new InvalidOperationException("A weak movement action sends outside its private graph.");
				}
				return new FsmEventTarget
				{
					target = FsmEventTarget.EventTarget.Self
				};
			}
			if (obj is FsmEvent)
			{
				return obj;
			}
			Type type = obj.GetType();
			if (type.IsPrimitive || type.IsEnum || type == typeof(string) || type.IsValueType)
			{
				return obj;
			}
			if (obj is FunctionCall functionCall)
			{
				if (functionCall.FunctionName != "FlipSprite")
				{
					throw new InvalidOperationException("Non-actor call in weak movement graph.");
				}
				return new FunctionCall
				{
					FunctionName = functionCall.FunctionName,
					ParameterType = "None",
					ObjectParameter = new FsmObject()
				};
			}
			throw new InvalidOperationException("Unsupported native weak action data: " + type.FullName);
		}
	}

	internal IWeakWalker Create(LocalSession session, PlayerSlot player, Func<bool> current)
	{
		Fsm fsm = Build(new Fsm(), player.Hero.gameObject);
		fsm.Owner = player.Hero;
		FsmState[] array = fsm.States;
		for (int i = 0; i < array.Length; i++)
		{
			array[i].SaveActions();
		}
		ActorFsmOwnership.Bind(session, player, fsm);
		Permission permission = new Permission(current);
		permissions.Add(fsm, permission);
		Walker walker = new Walker(session, player, fsm, permission);
		try
		{
			fsm.Init(player.Hero);
			fsm.Start();
			return walker;
		}
		catch (Exception original)
		{
			try
			{
				walker.Stop(ownsMotion: true);
			}
			catch (Exception cleanup)
			{
				throw RoutineErrors.Join("Native weak graph preparation and cleanup failed.", original, cleanup);
			}
			throw;
		}
	}
}
