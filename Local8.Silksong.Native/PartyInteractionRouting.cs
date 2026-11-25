using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HutongGames.PlayMaker;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyInteractionRouting
{
	internal sealed class StockView
	{
		internal readonly Component Reader;

		internal readonly PlayerSlot Player;

		internal readonly Func<bool> IsVisible;

		internal readonly Action Cancel;

		internal StockView(Component reader, PlayerSlot player, Func<bool> isVisible, Action cancel)
		{
			Reader = reader;
			Player = player;
			IsVisible = isVisible;
			Cancel = cancel;
		}
	}

	private sealed class Request
	{
		internal readonly InteractableBase Source;

		internal readonly PlayerSlot Player;

		internal readonly ActorHandle Handle;

		internal readonly ActorPreparation Identity;

		internal readonly HashSet<object> InputBlocks = new HashSet<object>(ReferenceComparer<object>.Instance);

		internal readonly HashSet<object> OpenPanes = new HashSet<object>(ReferenceComparer<object>.Instance);

		internal readonly HashSet<object> RejectedReaders = new HashSet<object>(ReferenceComparer<object>.Instance);

		internal ShopMenuStock? ShopStock;

		internal Dictionary<Component, StockView>? StockViews;

		internal int ToolMessages;

		internal bool Completed;

		internal bool Cancelling;

		internal bool PendingShop;

		internal double PendingUntil;

		internal double PendingLast;

		internal NPCControlBase? DialogueSource;

		internal readonly InteractionBodyTargets Targets;

		internal bool HasWork
		{
			get
			{
				if (Completed && OpenPanes.Count <= 0 && !PendingShop)
				{
					return ToolMessages > 0;
				}
				return true;
			}
		}

		internal Request(LocalSession s, InteractableBase source, PlayerSlot player, InteractionBodyTargets targets)
		{
			Source = source;
			Player = player;
			Handle = player.Handle;
			Identity = new ActorPreparation(s, player);
			Targets = targets;
		}
	}

	internal sealed class ManagerLease : IDisposable
	{
		private readonly InteractManager manager;

		private readonly object? player;

		private readonly object? handler;

		private readonly object? current;

		private readonly object? all;

		private readonly object selected;

		private bool disposed;

		internal bool Selected => Current.GetValue(manager) == selected;

		internal ManagerLease(InteractManager manager, Transform? body, InputHandler input, InteractableBase source, Transform? anchor)
		{
			this.manager = manager;
			player = Player.GetValue(manager);
			handler = Handler.GetValue(manager);
			current = Current.GetValue(manager);
			all = All.GetValue(manager);
			object value = (selected = Activator.CreateInstance(ReferenceType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new object[3]
			{
				source,
				anchor,
				Vector3.zero
			}, null));
			IList list = (IList)Activator.CreateInstance(All.FieldType);
			list.Add(value);
			Player.SetValue(manager, body);
			Handler.SetValue(manager, input);
			Current.SetValue(manager, value);
			All.SetValue(manager, list);
		}

		public void Dispose()
		{
			if (!disposed)
			{
				disposed = true;
				Player.SetValue(manager, player);
				Handler.SetValue(manager, handler);
				Current.SetValue(manager, current);
				All.SetValue(manager, all);
			}
		}
	}

	private readonly LocalSession s;

	private readonly Action<InteractableBase> cancelSource;

	private readonly Func<double> menuClock;

	private readonly Func<PlayerSlot, InteractionBodyTargets> targets;

	private readonly Dictionary<object, Request> owners = new Dictionary<object, Request>(ReferenceComparer<object>.Instance);

	private ConditionalWeakTable<object, Request> menuOwners = new ConditionalWeakTable<object, Request>();

	private Request? active;

	private int clearing;

	internal string LastError = "";

	private static readonly FieldAccess.InstanceField<HeroController, HashSet<object>> InputBlockers = FieldAccess.Instance<HeroController, HashSet<object>>("inputBlockers");

	private static readonly FieldInfo Player = FieldAccess.Field(typeof(InteractManager), "player");

	private static readonly FieldInfo Handler = FieldAccess.Field(typeof(InteractManager), "inputHandler");

	private static readonly FieldInfo Current = FieldAccess.Field(typeof(InteractManager), "currentInteractable");

	private static readonly FieldInfo All = FieldAccess.Field(typeof(InteractManager), "allInteractables");

	private static readonly Type ReferenceType = Current.FieldType;

	private static readonly Action<InteractableBase> Enable = FieldAccess.OpenMethod<Action<InteractableBase>>(typeof(InteractableBase), "EnableInteraction", Array.Empty<Type>());

	private static readonly FieldAccess.InstanceField<InteractableBase, bool> IsQueued = FieldAccess.Instance<InteractableBase, bool>("<IsQueued>k__BackingField");

	private static readonly FieldAccess.InstanceField<NPCControlBase, bool> WaitingToBegin = FieldAccess.Instance<NPCControlBase, bool>("isWaitingToBegin");

	private static readonly FieldAccess.InstanceField<DialogueBox, NPCControlBase?> Instigator = FieldAccess.Instance<DialogueBox, NPCControlBase>("instigator");

	private static readonly FieldAccess.StaticField<DialogueBox?> Dialogue = FieldAccess.Static<DialogueBox>(typeof(DialogueBox), "_instance");

	private static readonly FieldInfo Question = FieldAccess.Field(typeof(DialogueYesNoBox), "_instance");

	internal readonly DialogueCloseRoutines CloseRoutines;

	internal readonly NpcApproachLifetime Approaches;

	internal ShopMenuStock? CapturedStock
	{
		get
		{
			Request request = active;
			if (request == null || !MenuCurrent(request))
			{
				return null;
			}
			return request.ShopStock;
		}
	}

	internal long Version { get; private set; }

	internal InteractableBase? ActiveSource
	{
		get
		{
			if (active == null || !CurrentRequest(active) || active.Completed || active.Cancelling)
			{
				return null;
			}
			return active.Source;
		}
	}

	internal bool Busy
	{
		get
		{
			if (active != null && CurrentRequest(active))
			{
				return active.HasWork;
			}
			return false;
		}
	}

	internal StockView? CurrentStockView(Component reader)
	{
		Request request = active;
		if (request != null && request.Identity.Current)
		{
			Dictionary<Component, StockView>? stockViews = request.StockViews;
			if (stockViews != null && stockViews.TryGetValue(reader, out StockView value))
			{
				return value;
			}
		}
		return null;
	}

	internal StockView? OpenStockView(ShopMenuStock stock, Component reader, Fsm? list, Func<bool> isVisible, Action cancel)
	{
		Request request = active;
		if (request == null || (object)request.ShopStock != stock || !MenuCurrent(request) || request.Cancelling || s.Context.IsTargetSelection || !Available(request.Player) || (request.Completed && !request.PendingShop && request.OpenPanes.Count == 0))
		{
			return null;
		}
		object[] array = ((list != null) ? new object[2] { reader, list } : new object[1] { reader });
		StockView stockView = CurrentStockView(reader);
		if (stockView != null)
		{
			CloseStockView(stockView);
		}
		Request request2 = request;
		if (request2.StockViews == null)
		{
			request2.StockViews = new Dictionary<Component, StockView>(ReferenceComparer<Component>.Instance);
		}
		StockView stockView2 = new StockView(reader, request.Player, isVisible, cancel);
		request.StockViews.Add(reader, stockView2);
		request.OpenPanes.Add(reader);
		request.PendingShop = false;
		object[] array2 = array;
		foreach (object obj in array2)
		{
			menuOwners.Remove(obj);
			menuOwners.Add(obj, request);
			if (obj is Fsm target)
			{
				Bind(target);
			}
		}
		s.ReportFlow("menu", "stock-view-open reader=" + reader.GetType().Name + " dialogueCompleted=" + request.Completed, request.Player.Index + 1);
		return stockView2;
	}

	internal void CloseStockView(StockView view)
	{
		Request request = active;
		if (request?.StockViews != null && request.StockViews.TryGetValue(view.Reader, out StockView value) && value == view)
		{
			request.StockViews.Remove(view.Reader);
			request.OpenPanes.Remove(view.Reader);
			s.ReportFlow("menu", "stock-view-close reader=" + view.Reader.GetType().Name + " remaining=" + request.OpenPanes.Count, request.Player.Index + 1);
		}
	}

	private void ObserveStockViews(Request request)
	{
		Dictionary<Component, StockView> stockViews = request.StockViews;
		if (stockViews == null)
		{
			return;
		}
		List<StockView> list = null;
		foreach (StockView value in stockViews.Values)
		{
			if (!value.IsVisible())
			{
				(list ?? (list = new List<StockView>())).Add(value);
			}
		}
		if (list == null)
		{
			return;
		}
		foreach (StockView item in list)
		{
			CloseStockView(item);
		}
	}

	private void CloseStockViews(Request request, RoutineErrors errors)
	{
		if (request.StockViews == null)
		{
			return;
		}
		foreach (StockView item in new List<StockView>(request.StockViews.Values))
		{
			try
			{
				if (request.Identity.Current && item.IsVisible())
				{
					item.Cancel();
				}
			}
			catch (Exception error)
			{
				errors.Add(error);
			}
			finally
			{
				CloseStockView(item);
			}
		}
	}

	internal PartyInteractionRouting(LocalSession session, Action<InteractableBase>? cancelSource = null, Func<double>? menuClock = null, Func<PlayerSlot, InteractionBodyTargets>? targets = null)
	{
		s = session;
		this.cancelSource = cancelSource ?? new Action<InteractableBase>(CancelSource);
		this.menuClock = menuClock ?? ((Func<double>)(() => Time.unscaledTime));
		this.targets = targets ?? session.TargetBindings ?? ((Func<PlayerSlot, InteractionBodyTargets>)((PlayerSlot p) => new InteractionBodyTargets(session, p)));
		CloseRoutines = new DialogueCloseRoutines(session);
		Approaches = new NpcApproachLifetime(session);
	}

	internal PlayerSlot? CleanupOwner(InteractableBase source)
	{
		if (!owners.TryGetValue(source, out Request value) || !value.Identity.Current)
		{
			return null;
		}
		return value.Player;
	}

	internal PlayerSlot? ApproachOwner(NPCControlBase source, out object? token)
	{
		token = null;
		if (active == null || active.Completed || active.Cancelling || !CurrentRequest(active) || !owners.TryGetValue(source, out Request value) || value != active || ((object)value.DialogueSource != null && (object)value.DialogueSource != source))
		{
			return null;
		}
		token = value;
		return value.Player;
	}

	internal bool ApproachCurrent(object token, NPCControlBase source, bool cleanup = false)
	{
		if (token is Request request && request.Identity.Current)
		{
			bool num;
			if (!cleanup)
			{
				if (active != request || request.Completed || request.Cancelling)
				{
					goto IL_0069;
				}
				num = CurrentRequest(request);
			}
			else
			{
				if (active == null)
				{
					goto IL_0055;
				}
				num = active == request;
			}
			if (num)
			{
				goto IL_0055;
			}
		}
		goto IL_0069;
		IL_0069:
		return false;
		IL_0055:
		if ((object)request.DialogueSource != null)
		{
			return (object)request.DialogueSource == source;
		}
		return true;
	}

	internal void ApproachCompleted(object token, NPCControlBase source)
	{
		if (ApproachCurrent(token, source, cleanup: true) && token is Request request)
		{
			request.Completed = true;
		}
	}

	internal bool InputFor(PlayerSlot p)
	{
		if (active != null && active.Player == p && CurrentRequest(active) && (!active.Completed || active.OpenPanes.Count > 0 || active.PendingShop))
		{
			return !active.Cancelling;
		}
		return false;
	}

	internal bool HasBinding(object target)
	{
		Request value;
		if (!owners.ContainsKey(target))
		{
			return menuOwners.TryGetValue(target, out value);
		}
		return true;
	}

	private bool MenuCurrent(Request request)
	{
		if (active == request)
		{
			return CurrentRequest(request);
		}
		return false;
	}

	internal bool StaleMenu(object target)
	{
		if (TryMenu(target, out Request request))
		{
			return !MenuCurrent(request);
		}
		return false;
	}

	internal bool MenuInputAllowed(object target)
	{
		if (!TryMenu(target, out Request request))
		{
			return true;
		}
		bool flag = MenuCurrent(request) && (!request.Completed || request.OpenPanes.Count > 0 || request.PendingShop) && !request.Cancelling && Available(request.Player);
		if (!flag && s.FlowDiagnosticsEnabled && request.RejectedReaders.Add(target))
		{
			s.ReportFlow("menu", "input-rejected reader=" + target.GetType().Name + " generation=" + request.Handle.Generation + " current=" + CurrentRequest(request) + " completed=" + request.Completed + " panes=" + request.OpenPanes.Count + " cancelling=" + request.Cancelling, request.Player.Index + 1);
		}
		return flag;
	}

	private bool TryMenu(object target, out Request request)
	{
		if (menuOwners.TryGetValue(target, out request))
		{
			return true;
		}
		if (target is Fsm fsm)
		{
			object owner = fsm.Owner;
			if (owner != null && menuOwners.TryGetValue(owner, out request))
			{
				return true;
			}
		}
		request = null;
		return false;
	}

	internal bool ShopOpened(Fsm? caller, IEnumerable<object> readers, double now, ShopMenuStock? stock = null)
	{
		if (caller == null || active == null || active.Cancelling || !CurrentRequest(active) || s.Context.IsTargetSelection || For(caller) != active.Player || !PartyMath.Finite(now))
		{
			return false;
		}
		if ((object)stock != null)
		{
			Dictionary<Component, StockView>? stockViews = active.StockViews;
			if (stockViews != null && stockViews.Count > 0 && (object)active.ShopStock != stock)
			{
				return false;
			}
			active.ShopStock = stock;
		}
		active.PendingShop = active.OpenPanes.Count == 0;
		active.PendingUntil = now + 5.0;
		active.PendingLast = now;
		return CaptureMenuReaders(caller, readers);
	}

	internal void CaptureShop(Fsm? caller, ShopMenuStock stock)
	{
		if (caller == null || !stock || active == null || For(caller) != active.Player || s.Context.IsTargetSelection)
		{
			return;
		}
		GameObject gameObject = stock.gameObject;
		List<object> list = new List<object> { gameObject, stock };
		Component[] componentsInChildren = gameObject.GetComponentsInChildren<Component>(includeInactive: true);
		foreach (Component component in componentsInChildren)
		{
			list.Add(component);
			if (component is PlayMakerFSM playMakerFSM)
			{
				list.Add(playMakerFSM.Fsm);
			}
		}
		if (ShopOpened(caller, list, menuClock(), stock))
		{
			s.PrepareInventory(gameObject);
		}
	}

	internal bool CaptureMenuReaders(Fsm? caller, IEnumerable<object> readers)
	{
		if (caller == null || active == null || (active.Completed && active.OpenPanes.Count == 0 && !active.PendingShop) || active.Cancelling || !CurrentRequest(active) || s.Context.IsTargetSelection || For(caller) != active.Player)
		{
			LocalSession localSession = s;
			string[] array = new string[10]
			{
				"rejected native menu edge; fsm=",
				caller?.Name ?? "none",
				" active=",
				(active != null).ToString(),
				" completed=",
				(active?.Completed ?? false).ToString(),
				" selection=",
				s.Context.IsTargetSelection.ToString(),
				" binding=",
				null
			};
			object obj;
			if (caller != null)
			{
				PlayerSlot? playerSlot = For(caller);
				obj = ((playerSlot != null) ? new int?(playerSlot.Index + 1) : ((int?)null))?.ToString() ?? "none";
			}
			else
			{
				obj = "none";
			}
			array[9] = (string)obj;
			localSession.ReportFlow("menu", string.Concat(array));
			return false;
		}
		int num = 0;
		foreach (object reader in readers)
		{
			menuOwners.Remove(reader);
			menuOwners.Add(reader, active);
			if (reader is Fsm target)
			{
				Bind(target);
			}
			num++;
		}
		s.ReportFlow("menu", "owned native menu readers; fsm=" + caller.Name + " state=" + caller.ActiveStateName + " readers=" + num + " generation=" + active.Handle.Generation + " version=" + Version, active.Player.Index + 1);
		return true;
	}

	internal void CaptureMenu(Fsm? caller, GameObject root)
	{
		if (!root)
		{
			return;
		}
		List<object> list = new List<object> { root };
		Component[] componentsInChildren = root.GetComponentsInChildren<Component>(includeInactive: true);
		foreach (Component component in componentsInChildren)
		{
			list.Add(component);
			if (component is PlayMakerFSM playMakerFSM)
			{
				list.Add(playMakerFSM.Fsm);
			}
		}
		if (CaptureMenuReaders(caller, list))
		{
			s.PrepareInventory(root);
		}
	}

	internal bool PaneOpened(object pane, Fsm? caller, IEnumerable<object> readers)
	{
		if (active == null || active.Cancelling || !CurrentRequest(active) || s.Context.IsTargetSelection)
		{
			return false;
		}
		bool flag = TryMenu(pane, out Request request) && request == active;
		List<object> list = new List<object>(readers);
		if (!flag)
		{
			foreach (object item in list)
			{
				if (TryMenu(item, out Request request2) && request2 == active)
				{
					flag = true;
					break;
				}
			}
		}
		if (!flag && (caller == null || For(caller) != active.Player))
		{
			return false;
		}
		active.OpenPanes.Add(pane);
		active.PendingShop = false;
		foreach (object item2 in list)
		{
			menuOwners.Remove(item2);
			menuOwners.Add(item2, active);
			if (item2 is Fsm target)
			{
				Bind(target);
			}
		}
		menuOwners.Remove(pane);
		menuOwners.Add(pane, active);
		s.ReportFlow("menu", "pane-open type=" + pane.GetType().Name + " source=" + active.Source.GetType().Name + " generation=" + active.Handle.Generation + " dialogueCompleted=" + active.Completed, active.Player.Index + 1);
		return true;
	}

	internal void PaneClosed(object pane)
	{
		if (TryMenu(pane, out Request request) && active == request && request.OpenPanes.Remove(pane))
		{
			s.ReportFlow("menu", "pane-close type=" + pane.GetType().Name + " remaining=" + request.OpenPanes.Count + " generation=" + request.Handle.Generation, request.Player.Index + 1);
		}
	}

	internal void ReleaseBench(object bench, Fsm machine, object? token, bool rested)
	{
		if (token is Request request)
		{
			request.OpenPanes.Remove(bench);
			if (menuOwners.TryGetValue(bench, out Request value) && value == request)
			{
				menuOwners.Remove(bench);
			}
			if (menuOwners.TryGetValue(machine, out Request value2) && value2 == request)
			{
				menuOwners.Remove(machine);
			}
			if (rested && active == request)
			{
				request.Completed = true;
			}
			s.ReportFlow("bench", "released native bench activation generation=" + request.Handle.Generation + " rested=" + rested, request.Player.Index + 1);
		}
	}

	internal object? HoldBellway(Fsm machine, PlayerSlot player, object ticket)
	{
		Request request = active;
		if (request == null || request.Cancelling || !MenuCurrent(request) || !(request.Source is PlayMakerNPC) || request.Player != player || BoundFor(machine) != player)
		{
			return null;
		}
		request.OpenPanes.Add(ticket);
		return request;
	}

	internal bool OwnsBellway(object? token, object ticket)
	{
		if (token is Request request && MenuCurrent(request) && !request.Cancelling)
		{
			return request.OpenPanes.Contains(ticket);
		}
		return false;
	}

	internal void ReleaseBellway(object? token, object ticket)
	{
		if (token is Request request)
		{
			request.OpenPanes.Remove(ticket);
		}
	}

	internal Func<bool>? MenuWitness(PlayerSlot p)
	{
		Request request = active;
		if (request == null || request.Player != p || !CurrentRequest(request))
		{
			return null;
		}
		return () => active == request && CurrentRequest(request) && !request.Cancelling;
	}

	internal Action<Exception>? MenuFailure(PlayerSlot p)
	{
		Request request = active;
		if (request == null || request.Player != p || !CurrentRequest(request))
		{
			return null;
		}
		return (Exception error) =>
		{
			Failed(request, error);
		};
	}

	internal Action? HoldToolMessage(PlayerSlot p)
	{
		Request request = active;
		if (request == null || request.Player != p || !MenuCurrent(request) || request.Cancelling)
		{
			return null;
		}
		request.ToolMessages++;
		return () =>
		{
			request.ToolMessages--;
		};
	}

	internal bool Available(PlayerSlot p)
	{
		if (p.Requested && p.Ready && s.IsCurrent(p) && !p.Down && !p.Suspended && p.Connected && !p.WaitingForExit)
		{
			return p.Error.Length == 0;
		}
		return false;
	}

	private bool CurrentRequest(Request r)
	{
		if (r.Identity.Current && r.Player.Requested)
		{
			return r.Player.Ready;
		}
		return false;
	}

	internal PlayerSlot? ClosingOwner(DialogueBox box, NPCControlBase? npc, out object? token)
	{
		token = null;
		if ((object)npc == null || !owners.TryGetValue(npc, out Request value) || !owners.TryGetValue(box, out Request value2) || value != value2 || !value.Identity.Current || ((object)value.DialogueSource != null && (object)value.DialogueSource != npc))
		{
			return null;
		}
		token = value;
		return value.Player;
	}

	internal bool ClosingCurrent(object token)
	{
		if (token is Request request && request.Identity.Current)
		{
			if (active != null)
			{
				return active == request;
			}
			return true;
		}
		return false;
	}

	internal bool RouteInputBlock(HeroController receiver, object? blocker, Fsm? origin, bool add)
	{
		Request request = active;
		if (request == null || blocker == null || !request.Identity.Current || s.Context.IsTargetSelection)
		{
			return true;
		}
		if (!request.InputBlocks.Contains(blocker) && blocker != request.Source && blocker != request.DialogueSource && (origin == null || !owners.TryGetValue(origin, out Request value) || value != request))
		{
			return true;
		}
		PlayerSlot player = request.Player;
		if (add)
		{
			request.InputBlocks.Add(blocker);
		}
		else
		{
			request.InputBlocks.Remove(blocker);
		}
		if ((object)receiver == player.Hero)
		{
			return true;
		}
		HashSet<object> hashSet = InputBlockers.Get(player.Hero);
		if (add)
		{
			hashSet.Add(blocker);
		}
		else
		{
			hashSet.Remove(blocker);
		}
		s.ReportFlow("interaction", "input blocker " + (add ? "add" : "remove") + " redirected to initiator", player.Index + 1);
		return false;
	}

	private static void ReleaseInputBlocks(Request request)
	{
		if (request.InputBlocks.Count > 0 && request.Identity.Current)
		{
			foreach (object inputBlock in request.InputBlocks)
			{
				InputBlockers.Get(request.Player.Hero).Remove(inputBlock);
			}
		}
		request.InputBlocks.Clear();
	}

	internal PlayerSlot? BoundFor(object? target)
	{
		if (target == null || !owners.TryGetValue(target, out Request value) || !CurrentRequest(value))
		{
			return null;
		}
		return value.Player;
	}

	internal PlayerSlot? For(object? target)
	{
		if (target == null)
		{
			return null;
		}
		if (TryMenu(target, out Request request))
		{
			if (!MenuCurrent(request))
			{
				return null;
			}
			return request.Player;
		}
		if (owners.TryGetValue(target, out Request value))
		{
			if (!CurrentRequest(value))
			{
				return null;
			}
			return value.Player;
		}
		if (target is PlayMakerFSM playMakerFSM)
		{
			return For(playMakerFSM.Fsm);
		}
		if (target is DialogueBox instance)
		{
			return For(Instigator.Get(instance));
		}
		if (target is Fsm { Owner: { } owner } && (bool)owner && owners.TryGetValue(owner, out Request value2))
		{
			if (!CurrentRequest(value2))
			{
				return null;
			}
			return value2.Player;
		}
		return null;
	}

	internal bool Remember(InteractableBase source, PlayerSlot p)
	{
		if (clearing > 0 || !p.Requested || !p.Ready || !s.IsCurrent(p))
		{
			return false;
		}
		if (active != null && CurrentRequest(active) && active.HasWork)
		{
			if (!active.Cancelling && (object)active.Source == source)
			{
				return active.Player == p;
			}
			return false;
		}
		if (active != null)
		{
			ReleaseInputBlocks(active);
			active.Targets.Dispose();
		}
		owners.Clear();
		active = new Request(s, source, p, targets(p));
		owners[source] = active;
		Version++;
		return true;
	}

	internal void Bind(object? target)
	{
		if (target == null || active == null || !CurrentRequest(active))
		{
			return;
		}
		owners[target] = active;
		if (menuOwners.TryGetValue(target, out Request _))
		{
			menuOwners.Remove(target);
			menuOwners.Add(target, active);
		}
		if (target is Fsm fsm)
		{
			int count = active.Targets.Count;
			active.Targets.Bind(fsm);
			if (active.Targets.Count != count)
			{
				s.ReportFlow("interaction", "bound body targets fsm=" + fsm.Name + " refs=" + (active.Targets.Count - count) + " generation=" + active.Handle.Generation, active.Player.Index + 1);
			}
			ActorFsmOwnership.FromInteraction(s, active.Player, fsm);
			s.Benches?.Track(active.Source, active.Player, fsm);
		}
	}

	internal void BindTargets(InteractableBase source)
	{
		if (active == null || For(source) != active.Player)
		{
			return;
		}
		Type type = source.GetType();
		while (type != null && typeof(InteractableBase).IsAssignableFrom(type))
		{
			FieldInfo[] fields = type.GetFields(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			foreach (FieldInfo fieldInfo in fields)
			{
				if (fieldInfo.FieldType == typeof(PlayMakerFSM))
				{
					if (fieldInfo.GetValue(source) is PlayMakerFSM playMakerFSM && (bool)playMakerFSM)
					{
						Bind(playMakerFSM.Fsm);
					}
				}
				else
				{
					if (!(fieldInfo.FieldType == typeof(PlayMakerFSM[])) || !(fieldInfo.GetValue(source) is PlayMakerFSM[] array))
					{
						continue;
					}
					PlayMakerFSM[] array2 = array;
					foreach (PlayMakerFSM playMakerFSM2 in array2)
					{
						if ((bool)playMakerFSM2)
						{
							Bind(playMakerFSM2.Fsm);
						}
					}
				}
			}
			type = type.BaseType;
		}
		if (source is PlayMakerNPC { CustomEventTarget: { } customEventTarget } && (bool)customEventTarget)
		{
			Bind(customEventTarget.Fsm);
		}
	}

	internal bool LinkDialogue(Fsm? caller, NPCControlBase? npc)
	{
		if (caller == null || (object)npc == null || active == null || active.Completed || active.Cancelling || !CurrentRequest(active) || For(caller) != active.Player)
		{
			return false;
		}
		owners[npc] = active;
		active.DialogueSource = npc;
		BindTargets(npc);
		return true;
	}

	internal bool ForeignQueueBlocker(HeroController hero, InteractableBase? blocker)
	{
		if (((object)blocker == null || blocker is TransitionPoint) ? true : false)
		{
			return false;
		}
		PlayerSlot playerSlot = s.Context.Current ?? s.Primary;
		if ((object)playerSlot.Hero != hero || !s.IsCurrent(playerSlot) || s.Context.IsTargetSelection)
		{
			return false;
		}
		if (owners.TryGetValue(blocker, out Request value))
		{
			if (CurrentRequest(value))
			{
				return value.Player != playerSlot;
			}
			return false;
		}
		if (playerSlot.Index != 0)
		{
			if (!(blocker is NPCControlBase))
			{
				if (s.Primary.Data.atBench)
				{
					return blocker is InteractEvents;
				}
				return false;
			}
			return true;
		}
		return false;
	}

	internal bool CanReleaseBlocker(HeroController hero, InteractableBase? blocker)
	{
		if ((object)blocker == null)
		{
			return true;
		}
		if (blocker is TransitionPoint gate && TransitionLifetimes.Known(gate))
		{
			return TransitionLifetimes.MayRelease(hero, gate);
		}
		PlayerSlot playerSlot = s.Primary;
		if (owners.TryGetValue(blocker, out Request value))
		{
			if (!value.Identity.Current)
			{
				return false;
			}
			playerSlot = value.Player;
		}
		if (s.IsCurrent(playerSlot))
		{
			return (object)playerSlot.Hero == hero;
		}
		return false;
	}

	internal bool Begin(InteractableBase source)
	{
		PlayerSlot playerSlot = (s.Context.IsTargetSelection ? null : (s.Context.Current ?? s.Primary));
		if (playerSlot == null || !Available(playerSlot) || !Remember(source, playerSlot))
		{
			return false;
		}
		Request token = active;
		try
		{
			BindTargets(source);
			return true;
		}
		catch (Exception error)
		{
			Failed(token, error);
			throw;
		}
	}

	internal bool CurrentActivation(InteractableBase source, object token, PlayerSlot p)
	{
		if (active != null && active == token && (object)active.Source == source && active.Player == p && !active.Completed && !active.Cancelling && CurrentRequest(active))
		{
			return Available(p);
		}
		return false;
	}

	internal object? Token(InteractableBase source)
	{
		if (active == null || (object)active.Source != source)
		{
			return null;
		}
		return active;
	}

	internal bool CompletedActivation(InteractableBase source, object? token)
	{
		if (active != null && active == token && (object)active.Source == source)
		{
			return active.Completed;
		}
		return false;
	}

	internal void CancelActivation(object token)
	{
		if (active == token)
		{
			Cancel();
		}
	}

	internal void Failed(object? token, Exception error)
	{
		if (token != null && active == token)
		{
			Exception ex = Cancel();
			LastError = error.GetBaseException().Message + ((ex == null) ? "" : (" | Limpieza: " + ex.GetBaseException().Message));
		}
	}

	internal void Complete(InteractableBase source)
	{
		if (!ReceptaclePrompts.HoldCompletion(s, source) && !ReceptacleUnlocks.HoldCompletion(s, source) && (!(source is NPCControlBase instance) || !WaitingToBegin.Get(instance)) && active != null && owners.TryGetValue(source, out Request value) && active == value && ((object)value.DialogueSource == null || (object)value.DialogueSource == source))
		{
			active.Completed = true;
		}
	}

	internal void Disabled(InteractableBase source)
	{
		if (active != null && owners.TryGetValue(source, out Request value) && active == value)
		{
			IsQueued.Set(source, value: false);
			if ((object)value.DialogueSource == null || (object)value.DialogueSource == source)
			{
				IsQueued.Set(value.Source, value: false);
				active.Completed = true;
			}
		}
	}

	internal void Queued(InteractableBase source)
	{
		if (!source.IsQueued && !(InteractManager.BlockingInteractable == source) && (!(source is NPCControlBase instance) || !WaitingToBegin.Get(instance)) && !(source is PlayMakerNPC { IsRunningDialogue: not false }))
		{
			Complete(source);
		}
	}

	internal PlayerSlot? BindDialogue(NPCControlBase? source)
	{
		PlayerSlot playerSlot = For(source);
		if (playerSlot == null || active == null || active.Completed || active.Cancelling || playerSlot != active.Player || ((object)active.DialogueSource != null && (object)active.DialogueSource != source))
		{
			return null;
		}
		active.DialogueSource = source;
		DialogueBox dialogueBox = Dialogue.Get();
		if ((object)dialogueBox != null && (bool)dialogueBox)
		{
			Bind(dialogueBox);
		}
		return playerSlot;
	}

	internal void BindQuestion()
	{
		if (active == null || s.Context.Current != active.Player)
		{
			return;
		}
		DialogueYesNoBox dialogueYesNoBox = Question.GetValue(null) as DialogueYesNoBox;
		if (!dialogueYesNoBox)
		{
			return;
		}
		Bind(dialogueYesNoBox);
		BindUi(dialogueYesNoBox);
		string[] array = new string[2] { "pane", "uiList" };
		foreach (string name in array)
		{
			if (FieldAccess.Field(typeof(YesNoBox), name).GetValue(dialogueYesNoBox) is Component component && (bool)component)
			{
				BindUi(component);
			}
		}
	}

	private void BindUi(Component root)
	{
		Bind(root);
		Component[] componentsInChildren = root.GetComponentsInChildren<Component>(includeInactive: true);
		foreach (Component component in componentsInChildren)
		{
			if (component is InventoryPaneInput || component is UISelectionList || component is InventoryPaneBase)
			{
				Bind(component);
			}
			else if (component is PlayMakerFSM playMakerFSM)
			{
				Bind(playMakerFSM.Fsm);
			}
		}
	}

	internal bool Dispatch(InteractManager manager, PlayerSlot p, InteractableBase source, Transform? body, Transform? anchor)
	{
		if (!Available(p) || !Remember(source, p))
		{
			return false;
		}
		Request request = active;
		try
		{
			BindTargets(source);
			using (s.Context.Enter(p))
			{
				using ManagerLease managerLease = new ManagerLease(manager, body, s.Input, source, anchor);
				source.CanInteract();
				if (active != request || !CurrentRequest(request) || request.Completed || !Available(p) || !managerLease.Selected)
				{
					if (active == request)
					{
						request.Completed = true;
					}
					return false;
				}
				source.QueueInteraction();
				return true;
			}
		}
		catch (Exception error)
		{
			Failed(request, error);
			throw;
		}
	}

	internal static bool Pressed(HeroActions a)
	{
		if ((a.Up.WasPressed || a.Down.WasPressed) && !a.Left.IsPressed)
		{
			return !a.Right.IsPressed;
		}
		return false;
	}

	internal static int Rank(InteractPriority priority)
	{
		if (priority != InteractPriority.HighPriority)
		{
			return (priority == InteractPriority.Regular) ? 1 : 0;
		}
		return 2;
	}

	internal void ReconcileRequest()
	{
		Request request = active;
		if (request != null && CurrentRequest(request))
		{
			ObserveStockViews(request);
		}
		Request? request2 = active;
		if (request2 != null && request2.PendingShop)
		{
			double num = menuClock();
			if (PartyMath.Finite(num))
			{
				if (s.PanelOpen)
				{
					active.PendingUntil += Math.Max(0.0, num - active.PendingLast);
				}
				active.PendingLast = num;
				if (num > active.PendingUntil)
				{
					active.PendingShop = false;
					s.ReportFlow("menu", "shop edge expired without a native pane", active.Player.Index + 1);
				}
			}
		}
		if (active != null && CurrentRequest(active) && (active.Player.Down || active.Player.Error.Length > 0 || (!active.Completed && (bool)active.Source && active.Source.IsQueued && !s.Interactions.Contains(active.Source, active.Player))))
		{
			Cancel();
		}
		if (active != null && (!CurrentRequest(active) || !active.HasWork))
		{
			ReleaseInputBlocks(active);
			active.Targets.Dispose();
			owners.Clear();
			active = null;
			Version++;
		}
	}

	internal void Tick()
	{
		ReconcileRequest();
		if (active != null || !s.GameplayAllowed)
		{
			return;
		}
		InteractManager unsafeInstance = ManagerSingleton<InteractManager>.UnsafeInstance;
		if (!unsafeInstance)
		{
			return;
		}
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Index == 0 || !playerSlot.Alive || !playerSlot.Connected || playerSlot.Suspended || playerSlot.WaitingForExit || playerSlot.Error.Length > 0 || s.Transports.Has(playerSlot) || s.Rescue.IsGhost(playerSlot) || s.PanelInput.Blocked(playerSlot.Index, playerSlot.Actions) || !Pressed(playerSlot.Actions))
			{
				continue;
			}
			using (s.Context.Enter(playerSlot))
			{
				if (!InteractManager.CanInteract || !playerSlot.Hero.CanInteract())
				{
					continue;
				}
				InteractableBase interactableBase = s.Interactions.Select(playerSlot);
				if ((bool)interactableBase)
				{
					Dispatch(unsafeInstance, playerSlot, interactableBase, playerSlot.Hero.transform, interactableBase.PromptMarker ? interactableBase.PromptMarker : interactableBase.transform);
					if (interactableBase.IsDisabled || InteractManager.BlockingInteractable == interactableBase)
					{
						InteractManager.RemoveInteractible(interactableBase);
					}
					s.Trace?.Record("interaction-request", interactableBase.GetType().Name, playerSlot.Index + 1);
					if (active != null)
					{
						break;
					}
				}
			}
		}
	}

	private Exception? Cancel()
	{
		Request request = active;
		if (request == null || request.Cancelling)
		{
			return null;
		}
		if (!request.HasWork)
		{
			ReleaseInputBlocks(request);
			request.Targets.Dispose();
			owners.Clear();
			active = null;
			Version++;
			return null;
		}
		request.Cancelling = true;
		Exception result = null;
		try
		{
			IsQueued.Set(request.Source, value: false);
			if (request.Identity.Current)
			{
				using (s.Context.Enter(request.Player))
				{
					RoutineErrors errors = default;
					CloseStockViews(request, errors);
					foreach (object item in new List<object>(request.OpenPanes))
					{
						try
						{
							if (item is InventoryPaneBase inventoryPaneBase && (bool)inventoryPaneBase)
							{
								inventoryPaneBase.PaneEnd();
							}
						}
						catch (Exception error)
						{
							errors.Add(error);
						}
					}
					request.OpenPanes.Clear();
					try
					{
						ReceptaclePrompts.Cancel(s, request.Source);
					}
					catch (Exception error2)
					{
						errors.Add(error2);
					}
					try
					{
						cancelSource(request.DialogueSource ?? request.Source);
					}
					catch (Exception error3)
					{
						errors.Add(error3);
					}
					errors.Throw("Interaction cleanup failed.");
				}
			}
		}
		catch (Exception ex)
		{
			LastError = ex.GetBaseException().Message;
			result = ex;
		}
		finally
		{
			ReleaseInputBlocks(request);
			request.Targets.Dispose();
			if (active == request)
			{
				owners.Clear();
				active = null;
				Version++;
			}
		}
		return result;
	}

	private static void CancelSource(InteractableBase source)
	{
		if ((bool)source)
		{
			if (source is PlayMakerNPC playMakerNPC)
			{
				playMakerNPC.ForceEndDialogue();
			}
			else if (source is NPCControlBase nPCControlBase)
			{
				nPCControlBase.EndDialogue();
			}
			else
			{
				Enable(source);
			}
		}
	}

	internal void Retire(PlayerSlot p)
	{
		try
		{
			if (active != null && active.Player == p)
			{
				Cancel();
			}
		}
		finally
		{
			try
			{
				Approaches.Retire(p);
			}
			finally
			{
				CloseRoutines.Retire(p);
			}
		}
	}

	internal void Clear()
	{
		clearing++;
		try
		{
			if (active != null)
			{
				Cancel();
			}
		}
		finally
		{
			try
			{
				try
				{
					Approaches.Clear();
				}
				finally
				{
					CloseRoutines.Clear();
				}
			}
			finally
			{
				owners.Clear();
				active = null;
				Version++;
				clearing--;
			}
		}
	}

	internal object Snapshot()
	{
		return new
		{
			owner = ((active != null) ? (active.Player.Index + 1) : 0),
			source = active?.Source.GetType().Name,
			bindings = owners.Count,
			pendingShop = active?.PendingShop,
			pendingShopUntil = active?.PendingUntil,
			panes = active?.OpenPanes.Count,
			shopViews = (active?.StockViews?.Count).GetValueOrDefault(),
			bodyTargets = active?.Targets.Count,
			version = Version,
			error = LastError
		};
	}
}
