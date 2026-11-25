using System.Runtime.CompilerServices;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace Local8.Silksong.Native;

internal static class DialogueHandoff
{
	private sealed class Take
	{
		internal readonly ActorPreparation Identity;

		internal readonly Fsm Source;

		internal readonly Fsm Host;

		internal readonly PlayerSlot Player;

		internal readonly int Version;

		internal Take(LocalSession session, PlayerSlot player, Fsm source, Fsm host, int version)
		{
			Identity = new ActorPreparation(session, player);
			Player = player;
			Source = source;
			Host = host;
			Version = version;
		}
	}

	private static readonly ConditionalWeakTable<LocalSession, Take?[]> Takes = new ConditionalWeakTable<LocalSession, Take[]>();

	private static readonly WeakRecoveryBackend Controls = new WeakRecoveryBackend();

	internal static bool IsHandoff(FsmStateAction? action)
	{
		if (action is HeroControllerMethods heroControllerMethods && heroControllerMethods.method.ToString() == "RelinquishControlNotVelocity" && action.Fsm?.Name == "Dialogue" && action.Fsm.Host != null && action.State?.Name == "End On Ground")
		{
			return action.Fsm.ActiveState == action.State;
		}
		return false;
	}

	internal static void Observe(LocalSession session, HeroController hero, string method, FsmStateAction? action)
	{
		if (method != "RelinquishControlNotVelocity" || !hero.controlReqlinquished || !IsHandoff(action))
		{
			return;
		}
		PlayerSlot playerSlot = session.Resolve(hero);
		if (playerSlot != null && playerSlot.Index != 0 && session.Context.Current == playerSlot && session.IsCurrent(playerSlot))
		{
			Fsm fsm = action.Fsm;
			Takes.GetValue(session, (LocalSession _) => new Take[8])[playerSlot.Index] = new Take(session, playerSlot, fsm, fsm.Host, HeroController.ControlVersion);
		}
	}

	internal static void Tick(LocalSession session)
	{
		if (!Takes.TryGetValue(session, out Take[] value))
		{
			return;
		}
		for (int i = 1; i < value.Length; i++)
		{
			Take take = value[i];
			if (take == null)
			{
				continue;
			}
			PlayerSlot player = take.Player;
			if (!take.Identity.Current || !player.Hero.controlReqlinquished || player.ControlVersion != take.Version)
			{
				value[i] = null;
			}
			else
			{
				if (!NativeHandoffEnded(take.Source, take.Host))
				{
					continue;
				}
				using (session.Context.Enter(player))
				{
					if (HeroController.ControlVersion == take.Version && Controls.CanRestore(player))
					{
						value[i] = null;
						player.Hero.RegainControl();
						session.ReportFlow("interaction", "released completed native dialogue handoff; control version=" + take.Version, player.Index + 1);
					}
				}
			}
		}
	}

	internal static bool NativeHandoffEnded(Fsm source, Fsm host)
	{
		if (!source.Finished && !string.IsNullOrEmpty(source.ActiveStateName) && source.Host == host)
		{
			MonoBehaviour owner = source.Owner;
			if ((object)owner != null)
			{
				return !owner;
			}
			return false;
		}
		return true;
	}

	internal static void Clear(LocalSession session)
	{
		Takes.Remove(session);
	}
}
