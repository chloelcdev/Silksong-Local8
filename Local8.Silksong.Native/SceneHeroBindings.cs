using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;

namespace Local8.Silksong.Native;

internal static class SceneHeroBindings
{
	private sealed class Profile
	{
		internal readonly bool Weak;

		internal Profile(bool weak)
		{
			Weak = weak;
		}
	}

	private static readonly ConditionalWeakTable<Fsm, Profile> profiles = new ConditionalWeakTable<Fsm, Profile>();

	internal static object? AnimationTarget(FsmStateAction action)
	{
		return Target(action);
	}

	private static Profile ProfileFor(Fsm fsm)
	{
		if (profiles.TryGetValue(fsm, out Profile value))
		{
			return value;
		}
		bool flag = false;
		bool flag2 = false;
		bool flag3 = false;
		FsmState[] array = fsm.States ?? Array.Empty<FsmState>();
		FsmState[] array2 = array;
		for (int i = 0; i < array2.Length; i++)
		{
			FsmStateAction[] array3 = array2[i].Actions ?? Array.Empty<FsmStateAction>();
			foreach (FsmStateAction action in array3)
			{
				bool flag4;
				switch (Clip(action))
				{
				case "Weakened Stun":
				case "Weak Walk":
				case "Weak Fall":
					flag4 = true;
					break;
				default:
					flag4 = false;
					break;
				}
				if (flag4)
				{
					flag = true;
				}
				string? text = Method(action);
				if (text != null && text.StartsWith("RelinquishControl", StringComparison.Ordinal))
				{
					flag2 = true;
				}
				if (text == "RegainControl")
				{
					flag3 = true;
				}
			}
		}
		Profile profile = new Profile((flag & flag2) && (flag3 || Array.Exists(array, (FsmState state) => WeakEventRecovery.Handoff(state) != null)));
		if (profile.Weak || fsm.Initialized)
		{
			profiles.Add(fsm, profile);
		}
		return profile;
	}

	internal static Fsm? WeakRoot(Fsm? fsm)
	{
		// Per-player script copies are not weakness scripts of their own (SharedWeakness would start a
		// second run for the copy and close the real one).
		if (ShadowScripts.IsShadow(fsm))
		{
			return null;
		}
		int num = 0;
		while (fsm != null && num < 64)
		{
			if (ProfileFor(fsm).Weak)
			{
				return fsm;
			}
			num++;
			fsm = fsm.Host;
		}
		return null;
	}

	internal static bool Discover(LocalSession session, Fsm? fsm, Func<object?, PlayerSlot?>? resolve = null)
	{
		return DiscoverCore(session, fsm, resolve, 0);
	}

	private static bool DiscoverCore(LocalSession session, Fsm? fsm, Func<object?, PlayerSlot?>? resolve, int depth)
	{
		if (!session.Bound || fsm == null)
		{
			return false;
		}
		if (ActorFsmOwnership.TryOwner(session, fsm, out PlayerSlot _))
		{
			return true;
		}
		if (!ProfileFor(fsm).Weak)
		{
			int num;
			if (depth < 64 && fsm.Host != null)
			{
				num = (DiscoverCore(session, fsm.Host, resolve, depth + 1) ? 1 : 0);
				if (num != 0)
				{
					ActorFsmOwnership.Inherit(session, fsm, fsm.Host);
				}
			}
			else
			{
				num = 0;
			}
			return (byte)num != 0;
		}
		PlayerSlot playerSlot = null;
		bool flag = false;
		FsmState[] array = fsm.States ?? Array.Empty<FsmState>();
		for (int i = 0; i < array.Length; i++)
		{
			FsmStateAction[] array2 = array[i].Actions ?? Array.Empty<FsmStateAction>();
			for (int j = 0; j < array2.Length; j++)
			{
				object obj = Target(array2[j]);
				if (obj == null)
				{
					continue;
				}
				PlayerSlot playerSlot2 = ((resolve == null) ? session.Resolve(obj) : resolve(obj));
				if (playerSlot2 != null)
				{
					if (playerSlot != null && playerSlot != playerSlot2)
					{
						flag = true;
						break;
					}
					playerSlot = playerSlot2;
				}
			}
		}
		PlayerSlot playerSlot3 = session.InteractionRouting.For(fsm);
		if (playerSlot3 != null)
		{
			playerSlot = playerSlot3;
			flag = false;
		}
		if ((playerSlot == null) | flag)
		{
			return true;
		}
		playerSlot = PreferHeldPlayer(session, fsm, playerSlot);
		ActorFsmOwnership.BindScene(session, playerSlot, fsm);
		session.Trace?.Record("scene-hero", "weak-walk bound to native target; fsm=" + fsm.Name + " generation=" + playerSlot.Handle.Generation, playerSlot.Index + 1);
		return true;
	}

	// Before a guest spawns: a scene script that is already running, holds the only held player, has no
	// owner yet and will hand control back (RegainControl) belongs to that player. Binding it now keeps
	// all of its hero actions (animations, bind, regain) on that Hornet instead of the newcomer. Covers
	// scripts that took control before co-op bound, e.g. Tut_01's opening where Hornet lies on her side.
	internal static void AdoptRunningScripts(LocalSession session, PlayerSlot joining)
	{
		PlayerSlot? held = null;
		int count = 0;
		foreach (PlayerSlot slot in session.Slots)
		{
			if (slot != joining && slot.Requested && session.IsCurrent(slot) && (bool)slot.Hero && slot.Hero.controlReqlinquished && slot.Data != null && !slot.Data.atBench)
			{
				held = slot;
				count++;
			}
		}
		if (count != 1 || held == null)
		{
			return;
		}
		foreach (PlayMakerFSM item in PlayMakerFSM.FsmList.ToArray())
		{
			Fsm fsm = (((object)item == null || !item) ? null : item.Fsm);
			if (fsm == null || !fsm.Started || fsm.Finished || fsm.ActiveState == null || fsm.ActiveStateName == fsm.StartState || !item.gameObject.activeInHierarchy || session.Resolve(item.gameObject) != null || session.InteractionRouting.HasBinding(fsm) || ActorFsmOwnership.TryOwner(session, fsm, out PlayerSlot _))
			{
				continue;
			}
			bool regains = false;
			FsmState[] array = fsm.States ?? Array.Empty<FsmState>();
			foreach (FsmState state in array)
			{
				foreach (FsmStateAction action in state.Actions ?? Array.Empty<FsmStateAction>())
				{
					if (Method(action) == "RegainControl")
					{
						regains = true;
						break;
					}
				}
				if (regains)
				{
					break;
				}
			}
			if (regains)
			{
				ActorFsmOwnership.BindScene(session, held, fsm);
				session.ReportFlow("scene-hero", "adopted running scene script " + item.gameObject.name + "/" + fsm.Name + " state=" + fsm.ActiveStateName + " for held P" + (held.Index + 1) + " before P" + (joining.Index + 1) + " spawned", held.Index + 1);
				SequenceMirror.Begin(session, fsm, "adopted when P" + (joining.Index + 1) + " joined", relinquishing: false, held);
			}
		}
	}

	// Discovery resolves the FSM's hero references through the current player context. When a player
	// joins while a weakness/intro script is already running on another Hornet (Tut_01's lying-down
	// intro, the stumbles), discovery ran in the joiner's context and bound the script to the joiner:
	// the script's RegainControl then went to P2 and P1 stayed on the ground forever. A script that is
	// already past its start state belongs to the one player it is holding.
	private static PlayerSlot PreferHeldPlayer(LocalSession session, Fsm fsm, PlayerSlot resolved)
	{
		if (!fsm.Started || fsm.ActiveState == null || fsm.ActiveStateName == fsm.StartState || !resolved.Hero || resolved.Hero.controlReqlinquished)
		{
			return resolved;
		}
		PlayerSlot? held = null;
		int count = 0;
		foreach (PlayerSlot slot in session.Slots)
		{
			if (slot != resolved && slot.Requested && session.IsCurrent(slot) && (bool)slot.Hero && slot.Hero.controlReqlinquished && slot.Data != null && !slot.Data.atBench)
			{
				held = slot;
				count++;
			}
		}
		if (count != 1 || held == null)
		{
			if (count > 1)
			{
				session.ReportFlow("scene-hero", "WARNING weak script " + fsm.GameObject?.name + "/" + fsm.Name + " resolved to a free player while " + count + " players are held; kept P" + (resolved.Index + 1), resolved.Index + 1);
			}
			return resolved;
		}
		session.ReportFlow("scene-hero", "weak script " + fsm.GameObject?.name + "/" + fsm.Name + " state=" + fsm.ActiveStateName + " resolved to free P" + (resolved.Index + 1) + "; bound to held P" + (held.Index + 1) + " instead", held.Index + 1);
		return held;
	}

	internal static void CaptureOutput(LocalSession session, Fsm? source, object? target)
	{
		if (session.Bound && source != null && target != null)
		{
			PlayerSlot playerSlot = session.Resolve(target);
			if (playerSlot != null)
			{
				CaptureOutput(session, source, playerSlot);
			}
		}
	}

	internal static void CaptureOutput(LocalSession session, Fsm source, PlayerSlot player)
	{
		if (!session.Bound || !session.IsCurrent(player))
		{
			return;
		}
		List<Fsm> list = new List<Fsm>();
		Fsm fsm = source;
		int num = 0;
		while (fsm != null && num < 64)
		{
			list.Add(fsm);
			if (ActorFsmOwnership.TryOwner(session, fsm, out PlayerSlot player2))
			{
				for (int num2 = list.Count - 2; num2 >= 0; num2--)
				{
					ActorFsmOwnership.Inherit(session, list[num2], list[num2 + 1]);
				}
				break;
			}
			if (Discover(session, fsm))
			{
				if (!ActorFsmOwnership.TryOwner(session, fsm, out player2))
				{
					ActorFsmOwnership.BindScene(session, player, fsm);
				}
				for (int num3 = list.Count - 2; num3 >= 0; num3--)
				{
					ActorFsmOwnership.Inherit(session, list[num3], list[num3 + 1]);
				}
				session.Trace?.Record("scene-hero", "weak-walk GetHero output captured before Finish; fsm=" + fsm.Name + " generation=" + player.Handle.Generation, player.Index + 1);
				break;
			}
			num++;
			fsm = fsm.Host;
		}
	}

	private static string? Method(FsmStateAction action)
	{
		if (!(action is HeroControllerMethods heroControllerMethods))
		{
			if (!(action is SendMessage { functionCall: var functionCall }))
			{
				if (action is CallMethodProper { behaviour: var behaviour } callMethodProper && behaviour?.Value == "HeroController")
				{
					return callMethodProper.methodName?.Value;
				}
				return null;
			}
			return functionCall?.FunctionName;
		}
		return heroControllerMethods.method.ToString();
	}

	private static string? Clip(FsmStateAction action)
	{
		if (!(action is Tk2dPlayAnimation { clipName: var clipName }))
		{
			if (!(action is Tk2dPlayAnimationWithEvents { clipName: var clipName2 }))
			{
				if (!(action is Tk2dPlayAnimationWithEventsV2 { clipName: var clipName3 }))
				{
					if (action is Tk2dPlayAnimationWithEventsV3 { clipName: var clipName4 })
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

	private static object? Target(FsmStateAction action)
	{
		if (action is GetHero { storeResult: var storeResult })
		{
			return storeResult?.Value;
		}
		FsmOwnerDefault fsmOwnerDefault;
		if (!(action is Tk2dPlayAnimationWithEvents { clipName: var clipName } tk2dPlayAnimationWithEvents))
		{
			if (!(action is Tk2dPlayAnimationWithEventsV2 { clipName: var clipName2 } tk2dPlayAnimationWithEventsV))
			{
				if (!(action is Tk2dPlayAnimationWithEventsV3 { clipName: var clipName3 } tk2dPlayAnimationWithEventsV2))
				{
					if (!(action is SendMessage sendMessage))
					{
						if (action is CallMethodProper { behaviour: var behaviour } callMethodProper)
						{
							bool flag = behaviour?.Value == "HeroController";
							if (flag)
							{
								bool flag2;
								switch (Method(callMethodProper))
								{
								case "RelinquishControl":
								case "RelinquishControlNotVelocity":
								case "RegainControl":
								case "StopAnimationControl":
								case "StartAnimationControl":
									flag2 = true;
									break;
								default:
									flag2 = false;
									break;
								}
								flag = flag2;
							}
							if (flag)
							{
								fsmOwnerDefault = callMethodProper.gameObject;
								goto IL_02f7;
							}
						}
					}
					else
					{
						bool flag;
						switch (Method(sendMessage))
						{
						case "RelinquishControl":
						case "RelinquishControlNotVelocity":
						case "RegainControl":
						case "StopAnimationControl":
						case "StartAnimationControl":
							flag = true;
							break;
						default:
							flag = false;
							break;
						}
						if (flag)
						{
							fsmOwnerDefault = sendMessage.gameObject;
							goto IL_02f7;
						}
					}
				}
				else
				{
					bool flag;
					switch (clipName3?.Value)
					{
					case "Weakened Stun":
					case "Weakened Stun End":
					case "Weak Walk":
					case "Weak Rise To Idle":
					case "Weak Fall":
					case "Taunt CollapseHit":
						flag = true;
						break;
					default:
						flag = false;
						break;
					}
					if (flag)
					{
						fsmOwnerDefault = tk2dPlayAnimationWithEventsV2.gameObject;
						goto IL_02f7;
					}
				}
			}
			else
			{
				bool flag;
				switch (clipName2?.Value)
				{
				case "Weakened Stun":
				case "Weakened Stun End":
				case "Weak Walk":
				case "Weak Rise To Idle":
				case "Weak Fall":
				case "Taunt CollapseHit":
					flag = true;
					break;
				default:
					flag = false;
					break;
				}
				if (flag)
				{
					fsmOwnerDefault = tk2dPlayAnimationWithEventsV.gameObject;
					goto IL_02f7;
				}
			}
		}
		else
		{
			bool flag;
			switch (clipName?.Value)
			{
			case "Weakened Stun":
			case "Weakened Stun End":
			case "Weak Walk":
			case "Weak Rise To Idle":
			case "Weak Fall":
			case "Taunt CollapseHit":
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (flag)
			{
				fsmOwnerDefault = tk2dPlayAnimationWithEvents.gameObject;
				goto IL_02f7;
			}
		}
		fsmOwnerDefault = null;
		goto IL_02f7;
		IL_02f7:
		FsmOwnerDefault fsmOwnerDefault2 = fsmOwnerDefault;
		if (fsmOwnerDefault2 == null || fsmOwnerDefault2.OwnerOption != OwnerDefaultOption.SpecifyGameObject)
		{
			return null;
		}
		return fsmOwnerDefault2.GameObject?.Value;
	}
}
