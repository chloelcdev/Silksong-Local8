using System;
using System.Runtime.CompilerServices;
using GlobalEnums;

namespace Local8.Silksong.Native;

internal static class ReceptaclePrompts
{
	private sealed class Run
	{
		internal readonly LocalSession Session;

		internal readonly ItemReceptacle Source;

		internal readonly PlayerSlot Player;

		internal readonly ActorPreparation Identity;

		internal readonly object Token;

		internal readonly int Before;

		internal readonly int TalkVersion;

		internal readonly bool Free;

		internal readonly bool TalkOwned;

		internal readonly HeroTalkAnimation? Talk;

		internal bool Pending;

		internal bool Delivered;

		internal bool Cancelled;

		internal bool InspectionEnded;

		internal bool Identical
		{
			get
			{
				if (LocalSession.Active == Session && Identity.Current && Runs.TryGetValue(Source, out Run value) && value == this)
				{
					return Session.InteractionRouting.Token(Source) == Token;
				}
				return false;
			}
		}

		internal bool Current
		{
			get
			{
				if (Identical)
				{
					return Session.InteractionRouting.CurrentActivation(Source, Token, Player);
				}
				return false;
			}
		}

		internal Run(LocalSession s, ItemReceptacle source, PlayerSlot p, object token)
		{
			Session = s;
			Source = source;
			Player = p;
			Token = token;
			Identity = new ActorPreparation(s, p);
			Before = HeroController.ControlVersion;
			Talk = p.Talk;
			TalkVersion = p.Hero.AnimationControlVersion;
			TalkOwned = (object)Talk != null && (object)TalkSource.Get(Talk) == source && TalkControl.Get(Talk);
			Free = !p.Hero.controlReqlinquished && !p.Hero.IsBlocked(HeroLockStates.ControlLocked);
		}

		internal void Log(string phase)
		{
			Session.Trace?.Record("interaction", "item-handoff " + phase + " pending=" + Pending + " delivered=" + Delivered + " cancelled=" + Cancelled + " request=" + Session.InteractionRouting.Version + " capturedControl=" + Before + " currentControl=" + ((Session.Context.Current == Player) ? HeroController.ControlVersion : Player.ControlVersion), Player.Index + 1);
		}
	}

	private static readonly ConditionalWeakTable<ItemReceptacle, Run> Runs = new ConditionalWeakTable<ItemReceptacle, Run>();

	private static readonly FieldAccess.InstanceField<HeroTalkAnimation, NPCControlBase> TalkSource = FieldAccess.Instance<HeroTalkAnimation, NPCControlBase>("sourceAnimNpc");

	private static readonly FieldAccess.InstanceField<HeroTalkAnimation, bool> TalkControl = FieldAccess.Instance<HeroTalkAnimation, bool>("hasControl");

	private static readonly FieldAccess.InstanceField<ItemReceptacle, bool> QuestionOpened = FieldAccess.Instance<ItemReceptacle, bool>("yesNoOpened");

	private static readonly FieldAccess.InstanceField<InteractableBase, bool> Check = FieldAccess.Instance<InteractableBase, bool>("checkControlVersion");

	private static readonly FieldAccess.InstanceField<InteractableBase, int> Version = FieldAccess.Instance<InteractableBase, int>("expectedControlVersion");

	private static readonly FieldAccess.InstanceField<ItemReceptacle, bool> Skip = FieldAccess.Instance<ItemReceptacle, bool>("skipInspectOnUse");

	internal static bool CanTransferTalk(LocalSession s, ItemReceptacle source, PlayerSlot p)
	{
		if (Runs.TryGetValue(source, out Run value) && value.Current && value.Session == s && value.Player == p && value.TalkOwned && (object)p.Talk == value.Talk && (object)value.Talk != null && (object)TalkSource.Get(value.Talk) == source && TalkControl.Get(value.Talk))
		{
			return value.TalkVersion == p.Hero.AnimationControlVersion;
		}
		return false;
	}

	internal static void Begin(LocalSession s, ItemReceptacle source)
	{
		PlayerSlot playerSlot = s.InteractionRouting.BoundFor(source);
		object obj = s.InteractionRouting.Token(source);
		if (playerSlot != null && obj != null && !s.Context.IsTargetSelection && s.Context.Current == playerSlot && s.InteractionRouting.CurrentActivation(source, obj, playerSlot))
		{
			Runs.Remove(source);
			Runs.Add(source, new Run(s, source, playerSlot, obj));
		}
	}

	internal static void Prepared(ItemReceptacle source, bool hasItem)
	{
		if (Runs.TryGetValue(source, out Run value) && value.Current)
		{
			value.Pending = hasItem && !Skip.Get(source);
			Check.Set(source, value: true);
			Version.Set(source, value.Free ? (value.Before + 1) : value.Before);
			value.Log(hasItem ? "inspection awaiting question" : "inspection without item");
		}
	}

	internal static bool HoldCompletion(LocalSession s, InteractableBase source)
	{
		if (!(source is ItemReceptacle key) || !Runs.TryGetValue(key, out Run value) || value.Session != s || !value.Identity.Current || s.InteractionRouting.Token(source) != value.Token || !value.Pending || value.Cancelled)
		{
			return false;
		}
		value.InspectionEnded = true;
		return true;
	}

	internal static bool BlocksTravel(LocalSession s)
	{
		if (!ReceptacleUnlocks.Blocks(s))
		{
			if (s.InteractionRouting?.ActiveSource is ItemReceptacle key && Runs.TryGetValue(key, out Run value) && value.Session == s && value.Current)
			{
				return !value.Cancelled;
			}
			return false;
		}
		return true;
	}

	internal static Action Callback(ItemReceptacle source, Action callback)
	{
		if (!Runs.TryGetValue(source, out Run run) || !run.Pending)
		{
			return callback;
		}
		return () =>
		{
			if (!run.Delivered && !run.Cancelled)
			{
				if (run.Current)
				{
					using (run.Session.Context.Enter(run.Player))
					{
						if (!run.Free || HeroController.ControlVersion != run.Before + 1 || run.Player.Hero.IsBlocked(HeroLockStates.ControlLocked))
						{
							run.Log("cancelled after newer control owner");
							run.Session.InteractionRouting.CancelActivation(run.Token);
							return;
						}
						run.Delivered = true;
						run.Pending = false;
						run.Log("opening owned question");
						try
						{
							callback();
							return;
						}
						catch (Exception error)
						{
							run.Session.InteractionRouting.Failed(run.Token, error);
							throw;
						}
					}
				}
				run.Log("rejected unavailable or obsolete callback");
				if (run.Identical)
				{
					run.Session.InteractionRouting.CancelActivation(run.Token);
				}
			}
		};
	}

	internal static void Cancel(LocalSession s, InteractableBase source)
	{
		if (source is ItemReceptacle itemReceptacle && Runs.TryGetValue(itemReceptacle, out Run value) && value.Session == s && value.Identity.Current && s.InteractionRouting.Token(source) == value.Token)
		{
			value.Cancelled = true;
			value.Pending = false;
			QuestionOpened.Set(itemReceptacle, value.InspectionEnded);
			value.Log("cancelled exact activation");
		}
	}
}
