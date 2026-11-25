using System;
using System.Collections.Generic;
using System.Linq;
using HutongGames.PlayMaker;
using InControl;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyInventory
{
	private sealed class NativePause : IDisposable
	{
		private TimeManager.TimeControlInstance? control = TimeManager.CreateTimeControl(0f);

		public void Dispose()
		{
			TimeManager.TimeControlInstance? timeControlInstance = control;
			control = null;
			timeControlInstance?.Release();
		}
	}

	internal readonly struct NativeCall : IDisposable
	{
		private readonly PartyInventory? menu;

		private readonly int level;

		internal readonly NativeContext.Lease Context;

		internal NativeCall(PartyInventory menu, int level, NativeContext.Lease context)
		{
			this.menu = menu;
			this.level = level;
			Context = context;
		}

		public void Dispose()
		{
			if (menu == null || menu.nativeDepth < level)
			{
				return;
			}
			if (menu.nativeDepth != level)
			{
				throw new InvalidOperationException("Inventory native calls must close in reverse order.");
			}
			try
			{
				Context.Dispose();
			}
			finally
			{
				menu.nativeDepth--;
			}
		}
	}

	private readonly LocalSession s;

	private readonly Func<IDisposable> createPause;

	private IDisposable? pause;

	private int nativeDepth;

	private PlayerSlot? owner;

	private ActorHandle handle;

	private ActorPreparation closedIdentity;

	private PlayerSlot? lastClosedOwner;

	private float closeStarted = float.NaN;

	private int lastNativeCloseFrame = -10;

	private const float NativeCloseGrace = 0.65f;

	private InventoryPaneList? root;

	private InventoryPaneList? prepared;

	private bool opened;

	private bool closing;

	private bool closeRequested;

	private bool crestPane;

	private bool crestDismissed;

	private bool direct;

	private Fsm? restingMachine;

	private string? restingState;

	private readonly List<Renderer> hiddenRenderers = new List<Renderer>();

	private readonly List<Canvas> hiddenCanvases = new List<Canvas>();

	private InventoryPaneList? pendingPaneList;

	private InventoryPane? activePane;

	private InventoryPane? pendingPane;

	private bool nativeClosingNotified;

	private int pendingPaneFrame = -1;

	private bool pendingTools;

	private float requestedAt;

	private int closedFrame;

	private readonly Dictionary<Component, bool> members = new Dictionary<Component, bool>(ReferenceComparer<Component>.Instance);

	private static readonly FieldAccess.StaticField<InventoryPaneList?> Instance = FieldAccess.Static<InventoryPaneList>(typeof(InventoryPaneList), "_instance");

	private static readonly FieldAccess.StaticField<object?> Blocker = FieldAccess.Static<object>(typeof(GameManager), "_inventoryInputBlocker");

	private static readonly FieldAccess.InstanceField<HeroController, HashSet<object>> InputBlockers = FieldAccess.Instance<HeroController, HashSet<object>>("inputBlockers");

	internal string LastError = "";

	internal bool Active => owner != null;

	internal bool Opened
	{
		get
		{
			if (owner != null)
			{
				return opened;
			}
			return false;
		}
	}

	internal bool Closing => closing;

	internal bool EquipmentOpen
	{
		get
		{
			if (Opened && !closing && !closeRequested && !s.PanelOpen && Owner != null && crestPane)
			{
				return !crestDismissed;
			}
			return false;
		}
	}

	internal bool Direct => direct;

	internal bool EquipmentVisible => EquipmentOpen;

	internal bool NativePaneVisible
	{
		get
		{
			if (Opened && !closing && !closeRequested && !direct)
			{
				return (object)activePane != null;
			}
			return false;
		}
	}

	internal bool SuppressListener
	{
		get
		{
			if (!direct && !closeRequested)
			{
				return closing;
			}
			return true;
		}
	}

	internal bool CanRecoverForExit
	{
		get
		{
			if (direct || (!closeRequested && !closing && (!Opened || (object)activePane != null)))
			{
				return HasOrphanedBlocker;
			}
			return true;
		}
	}

	internal bool HasOrphanedBlocker
	{
		get
		{
			if (Active || !closedIdentity.Current || lastClosedOwner == null)
			{
				return false;
			}
			if (!lastClosedOwner.Data.isInventoryOpen)
			{
				object obj = Blocker.Get();
				if (obj != null)
				{
					return InputBlockers.Get(lastClosedOwner.Hero)?.Contains(obj) ?? false;
				}
				return false;
			}
			return true;
		}
	}

	internal long Version { get; private set; }

	internal PlayerSlot? Owner
	{
		get
		{
			if (owner == null || !(owner.Handle == handle) || !s.IsCurrent(owner))
			{
				return null;
			}
			return owner;
		}
	}

	internal string State
	{
		get
		{
			if (owner != null)
			{
				return "P" + (owner.Index + 1) + ":" + (closing ? "closing" : (opened ? "open" : "opening")) + (closeRequested ? ":cancel-requested" : "");
			}
			return "closed";
		}
	}

	internal bool ApplyingNativePause => nativeDepth > 0;

	internal PartyInventory(LocalSession session, Func<IDisposable>? createPause = null)
	{
		s = session;
		this.createPause = createPause ?? ((Func<IDisposable>)(() => new NativePause()));
	}

	internal bool RejectLateOpen(int frame)
	{
		if (!Active && closedIdentity.Current)
		{
			return (uint)(frame - lastNativeCloseFrame) <= 2u;
		}
		return false;
	}

	internal void RecoverForExit()
	{
		if (HasOrphanedBlocker)
		{
			RepairClosedOwner();
		}
		else if (CanRecoverForExit)
		{
			RequestClose();
			Tick();
		}
	}

	private void RepairClosedOwner()
	{
		if (!HasOrphanedBlocker)
		{
			return;
		}
		PlayerSlot playerSlot = lastClosedOwner;
		if (playerSlot == null)
		{
			return;
		}
		using (s.Context.Enter(playerSlot))
		{
			ClearNativeInput(playerSlot);
			s.ReportFlow("equipment", "released late inventory input after close", playerSlot.Index + 1);
		}
	}

	internal void DismissEquipment()
	{
		if (direct)
		{
			RequestClose();
		}
		else
		{
			crestDismissed = true;
		}
	}

	internal void PaneBegan(InventoryPaneList list, InventoryPane pane, InventoryPane? resolved = null, int frame = 0)
	{
		if ((owner == null) ? ((object)list != Instance.Get()) : ((object)list != root))
		{
			return;
		}
		InventoryPane pane2 = list.GetPane(InventoryPaneList.PaneTypes.Tools);
		bool flag = (object)pane2 != null && ((object)pane == pane2 || (object)resolved == pane2 || ((object)resolved != null && (object)resolved.RootPane == pane2));
		if (owner == null)
		{
			pendingPaneList = list;
			pendingPane = resolved ?? pane;
			pendingPaneFrame = frame;
			pendingTools = flag;
			return;
		}
		activePane = resolved ?? pane;
		if (crestPane != flag)
		{
			crestPane = flag;
			crestDismissed = false;
			s.ReportFlow("equipment", "native crest pane=" + flag, owner.Index + 1);
		}
	}

	internal bool InputFor(PlayerSlot p)
	{
		if (Owner == p)
		{
			return !closeRequested;
		}
		return false;
	}

	internal bool Claim(PlayerSlot p, float now)
	{
		if (owner != null)
		{
			return Owner == p;
		}
		PartySequences sequences = s.Sequences;
		if (sequences != null && sequences.BlocksInventory)
		{
			return false;
		}
		if (!p.Ready || !s.IsCurrent(p))
		{
			return false;
		}
		owner = p;
		handle = p.Handle;
		Version++;
		requestedAt = now;
		opened = (closing = (closeRequested = false));
		crestPane = (crestDismissed = (direct = false));
		members.Clear();
		PlayerSlot[] slots = s.Slots;
		for (int i = 0; i < slots.Length; i++)
		{
			slots[i].ClearNailArtInput();
		}
		return true;
	}

	internal void Prepare()
	{
		InventoryPaneList inventoryPaneList = Instance.Get();
		if ((bool)inventoryPaneList && !(prepared == inventoryPaneList))
		{
			s.PrepareInventory(inventoryPaneList.gameObject);
			prepared = inventoryPaneList;
		}
	}

	internal bool TrySeatedPrimaryShortcut()
	{
		if (Active || s.Count < 2 || !s.GameplayAllowed || s.Transitions.Pending)
		{
			return false;
		}
		PlayerSlot primary = s.Primary;
		if (!primary.Alive || !primary.Connected || primary.Suspended || primary.WaitingForExit || !primary.Data.atBench || primary.Data.disableInventory || s.Rescue.IsGhost(primary) || s.Sequences.BlocksInventory)
		{
			return false;
		}
		HeroActions actions = primary.Actions;
		if (!actions.OpenInventory.WasPressed && !actions.OpenInventoryTools.WasPressed && !actions.SwipeInventoryTools.WasPressed)
		{
			return false;
		}
		using (s.Context.Enter(primary))
		{
			InteractableBase blockingInteractable = InteractManager.BlockingInteractable;
			if (((bool)blockingInteractable && !s.Benches.OwnsRestBlocker(blockingInteractable)) || GenericMessageCanvas.IsActive || !s.MenuInput.Allows(primary))
			{
				return false;
			}
			if (!OpenDirect(primary, Time.unscaledTime))
			{
				return false;
			}
			s.ReportFlow("equipment", "opened party equipment while P1 was seated", primary.Index + 1);
			return true;
		}
	}

	internal bool TryDirectShortcut()
	{
		if (direct)
		{
			return true;
		}
		if (owner != null || s.Count < 2 || !s.GameplayAllowed || s.Transitions.Pending)
		{
			return false;
		}
		bool result = false;
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (!playerSlot.Alive || !playerSlot.Connected || playerSlot.Suspended || playerSlot.WaitingForExit || s.Rescue.IsGhost(playerSlot) || InventoryPaneInput.GetInventoryInputPressed(playerSlot.Actions) != InventoryPaneList.PaneTypes.Tools)
			{
				continue;
			}
			result = true;
			if (!playerSlot.Actions.OpenInventoryTools.WasPressed && !playerSlot.Actions.SwipeInventoryTools.WasPressed)
			{
				continue;
			}
			using (s.Context.Enter(playerSlot))
			{
				if (!playerSlot.Hero.CanOpenInventory() || !OpenDirect(playerSlot, Time.unscaledTime))
				{
					continue;
				}
				s.ReportFlow("equipment", "opened direct without the native inventory", playerSlot.Index + 1);
				return true;
			}
		}
		return result;
	}

	internal bool OpenDirect(PlayerSlot p, float now)
	{
		if (Active || !Claim(p, now))
		{
			return false;
		}
		direct = (opened = (crestPane = true));
		try
		{
			ApplyPause(0f);
			return true;
		}
		catch
		{
			Release();
			throw;
		}
	}

	internal bool NativeListener(Fsm f)
	{
		PlayMakerFSM inventoryFSM = s.Manager.inventoryFSM;
		InventoryPaneList inventoryPaneList = Instance.Get();
		if ((object)inventoryFSM == null || !inventoryFSM || inventoryFSM.Fsm != f)
		{
			if ((object)inventoryPaneList != null && (bool)inventoryPaneList && (bool)f.Owner)
			{
				return f.GameObject == inventoryPaneList.gameObject;
			}
			return false;
		}
		return true;
	}

	internal void RememberRestingState()
	{
		PlayMakerFSM inventoryFSM = s.Manager.inventoryFSM;
		if (!Active && !s.Primary.Data.isInventoryOpen && (bool)inventoryFSM)
		{
			Fsm fsm = inventoryFSM.Fsm;
			if (!string.IsNullOrEmpty(fsm.ActiveStateName))
			{
				restingMachine = fsm;
				restingState = fsm.ActiveStateName;
			}
		}
	}

	internal PlayerSlot? Listen(Fsm f)
	{
		InventoryPaneList inventoryPaneList = Instance.Get();
		if (!inventoryPaneList || !NativeListener(f))
		{
			return null;
		}
		root = inventoryPaneList;
		if (owner != null)
		{
			return Owner;
		}
		if (s.Count < 2 || !s.GameplayAllowed || s.Transitions.Pending)
		{
			return null;
		}
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (!playerSlot.Alive || !playerSlot.Connected || playerSlot.Suspended || playerSlot.WaitingForExit || s.Rescue.IsGhost(playerSlot) || InventoryPaneInput.GetInventoryInputPressed(playerSlot.Actions) < InventoryPaneList.PaneTypes.Inv)
			{
				continue;
			}
			using (s.Context.Enter(playerSlot))
			{
				if (playerSlot.Hero.CanOpenInventory())
				{
					RememberRestingState();
					Prepare();
					if (Claim(playerSlot, Time.unscaledTime))
					{
						RestoreNativePresentation();
						return playerSlot;
					}
				}
			}
		}
		return null;
	}

	internal void ClaimNativeOpen(bool value)
	{
		if (!value || owner != null || !s.Bound || s.Count < 2 || !s.RoomReady || s.PanelOpen || s.Context.IsTargetSelection)
		{
			return;
		}
		PlayerSlot playerSlot = s.Context.Current ?? s.Primary;
		if (!playerSlot.Alive || !playerSlot.Connected || playerSlot.Suspended || playerSlot.WaitingForExit || s.Rescue.IsGhost(playerSlot))
		{
			return;
		}
		InventoryPaneList inventoryPaneList = Instance.Get();
		if ((bool)inventoryPaneList && Claim(playerSlot, Time.unscaledTime))
		{
			root = inventoryPaneList;
			RestoreNativePresentation();
			if ((object)inventoryPaneList == pendingPaneList && Time.frameCount - pendingPaneFrame <= 2)
			{
				crestPane = pendingTools;
				activePane = pendingPane;
			}
			pendingPaneList = null;
			pendingPane = null;
			pendingPaneFrame = -1;
			Prepare();
			s.ReportFlow("equipment", "adopted native inventory opening crest=" + crestPane, playerSlot.Index + 1);
		}
	}

	internal bool Contains(Component component)
	{
		if (!root || !component)
		{
			return false;
		}
		if (members.TryGetValue(component, out var value))
		{
			return value;
		}
		value = component.transform == root.transform || component.transform.IsChildOf(root.transform);
		members[component] = value;
		return value;
	}

	internal PlayerSlot? For(object value)
	{
		PlayerSlot playerSlot = Owner;
		if (playerSlot == null || direct)
		{
			return null;
		}
		if (value is Fsm f && NativeListener(f))
		{
			return playerSlot;
		}
		Component component = ((value is Fsm fsm) ? fsm.Owner : (value as Component));
		if (!component || !Contains(component))
		{
			return null;
		}
		return playerSlot;
	}

	internal NativeContext.Lease Enter()
	{
		return s.Context.Enter(Owner);
	}

	internal NativeCall BeginNativeCall()
	{
		PlayerSlot playerSlot = Owner;
		if (playerSlot == null || direct)
		{
			return default;
		}
		NativeContext.Lease context = s.Context.Enter(playerSlot);
		return new NativeCall(this, ++nativeDepth, context);
	}

	internal void ApplyPause(float scale)
	{
		using (s.Context.Enter(s.Primary))
		{
			if (scale <= 0.01f && !closeRequested && pause == null)
			{
				pause = createPause();
			}
		}
	}

	private void ReleasePause()
	{
		IDisposable? disposable = pause;
		pause = null;
		disposable?.Dispose();
	}

	internal static Platform.MenuActions MenuAction(HeroActions actions, bool ignoreAttack, bool continuous)
	{
		if (Press(actions.MenuSubmit) || Press(actions.Jump))
		{
			return Platform.MenuActions.Submit;
		}
		if (Press(actions.MenuCancel) || (!ignoreAttack && Press(actions.Attack)) || Press(actions.Cast))
		{
			return Platform.MenuActions.Cancel;
		}
		if (Press(actions.MenuExtra) || Press(actions.Dash))
		{
			return Platform.MenuActions.Extra;
		}
		if (Press(actions.MenuSuper) || Press(actions.DreamNail))
		{
			return Platform.MenuActions.Super;
		}
		return Platform.MenuActions.None;
		bool Press(PlayerAction action)
		{
			if (!continuous)
			{
				return action.WasPressed;
			}
			return action.IsPressed;
		}
	}

	internal void Observe(bool value, int frame)
	{
		if (owner != null && !direct)
		{
			if (value)
			{
				opened = true;
				closing = false;
			}
			else if (opened || pause != null)
			{
				opened = true;
				closing = true;
				closedFrame = frame;
			}
		}
	}

	internal bool CanRelease(float now, int frame)
	{
		if (owner == null)
		{
			return false;
		}
		if (!opened)
		{
			if (!float.IsNaN(now))
			{
				return now - requestedAt >= 2f;
			}
			return false;
		}
		if (closing && frame - closedFrame >= 2)
		{
			return !owner.Data.isInventoryOpen;
		}
		return false;
	}

	internal void RequestClose()
	{
		if (owner != null)
		{
			closeRequested = true;
		}
	}

	internal void ClosingNotification(InventoryPaneList list)
	{
		if (Owner != null && (object)root == list)
		{
			nativeClosingNotified = true;
		}
	}

	internal void AdvanceClose(float now, Action cancel, Action finish)
	{
		if (owner == null || direct || !closeRequested || s.PanelOpen || !PartyMath.Finite(now))
		{
			return;
		}
		long version = Version;
		if (float.IsNaN(closeStarted))
		{
			closeStarted = now;
			try
			{
				using (s.Context.Enter(s.Primary))
				{
					ReleasePause();
				}
			}
			catch (Exception ex)
			{
				LastError = ex.ToString();
			}
			s.ReportFlow("equipment", "native close requested", owner.Index + 1);
			try
			{
				cancel();
			}
			catch (Exception ex2)
			{
				LastError = ex2.ToString();
			}
		}
		if (Version == version && owner != null && now - closeStarted >= 0.65f)
		{
			finish();
		}
	}

	private void CancelNativePane()
	{
		PlayerSlot playerSlot = Owner;
		if (playerSlot == null)
		{
			return;
		}
		using (s.Context.Enter(playerSlot))
		{
			PlayMakerFSM inventoryFSM = s.Manager.inventoryFSM;
			if (!inventoryFSM)
			{
				return;
			}
			try
			{
				HideNativePresentation();
			}
			finally
			{
				inventoryFSM.SendEvent("INVENTORY CANCEL");
			}
		}
	}

	private void HideNativePresentation()
	{
		PlayMakerFSM inventoryFSM = s.Manager.inventoryFSM;
		if (!inventoryFSM || hiddenRenderers.Count != 0 || hiddenCanvases.Count != 0)
		{
			return;
		}
		Renderer[] componentsInChildren = inventoryFSM.GetComponentsInChildren<Renderer>(includeInactive: true);
		foreach (Renderer renderer in componentsInChildren)
		{
			if ((bool)renderer && !renderer.forceRenderingOff)
			{
				hiddenRenderers.Add(renderer);
				renderer.forceRenderingOff = true;
			}
		}
		Canvas[] componentsInChildren2 = inventoryFSM.GetComponentsInChildren<Canvas>(includeInactive: true);
		foreach (Canvas canvas in componentsInChildren2)
		{
			if ((bool)canvas && canvas.enabled)
			{
				hiddenCanvases.Add(canvas);
				canvas.enabled = false;
			}
		}
	}

	private void RestoreNativePresentation()
	{
		foreach (Renderer hiddenRenderer in hiddenRenderers)
		{
			if ((bool)hiddenRenderer)
			{
				hiddenRenderer.forceRenderingOff = false;
			}
		}
		foreach (Canvas hiddenCanvase in hiddenCanvases)
		{
			if ((bool)hiddenCanvase)
			{
				hiddenCanvase.enabled = true;
			}
		}
		hiddenRenderers.Clear();
		hiddenCanvases.Clear();
	}

	private void RecoverNativeClose()
	{
		PlayerSlot p = Owner;
		InventoryPaneList inventoryPaneList = root;
		InventoryPane inventoryPane = activePane;
		long activation = Version;
		if (p == null)
		{
			return;
		}
		try
		{
			using (s.Context.Enter(p))
			{
				if ((bool)inventoryPaneList && (object)inventoryPaneList == Instance.Get())
				{
					if (!nativeClosingNotified && opened)
					{
						inventoryPaneList.OnClosingInventory();
					}
					if (Current() && (bool)inventoryPane && Contains(inventoryPane) && inventoryPane.IsPaneActive)
					{
						inventoryPane.PaneEnd();
						if (Current() && (bool)inventoryPane)
						{
							inventoryPane.gameObject.SetActive(value: false);
						}
					}
				}
				PlayMakerFSM inventoryFSM = s.Manager.inventoryFSM;
				if (Current() && (bool)inventoryFSM && inventoryFSM.Fsm == restingMachine && restingState != null && !string.Equals(restingMachine.ActiveStateName, restingState, StringComparison.Ordinal))
				{
					restingMachine.SetState(restingState);
				}
			}
		}
		catch (Exception ex)
		{
			LastError = ex.ToString();
		}
		finally
		{
			if (Current())
			{
				try
				{
					using (s.Context.Enter(p))
					{
						if (p.Data.isInventoryOpen)
						{
							s.Manager.SetIsInventoryOpen(value: false);
						}
					}
				}
				catch (Exception ex2)
				{
					LastError = ex2.ToString();
				}
				finally
				{
					if (Current())
					{
						FinishNativeClose(p, forced: true);
					}
				}
			}
		}
		bool Current()
		{
			if (Version == activation)
			{
				return Owner == p;
			}
			return false;
		}
	}

	private bool NativeGraphIdle()
	{
		PlayMakerFSM inventoryFSM = s.Manager.inventoryFSM;
		if ((bool)inventoryFSM)
		{
			if (inventoryFSM.Fsm == restingMachine)
			{
				return string.Equals(inventoryFSM.Fsm.ActiveStateName, restingState, StringComparison.Ordinal);
			}
			return false;
		}
		return true;
	}

	private void FinishNativeClose(PlayerSlot p, bool forced)
	{
		try
		{
			if (forced)
			{
				HideNativePresentation();
			}
		}
		catch (Exception ex)
		{
			LastError = ex.ToString();
		}
		finally
		{
			lastClosedOwner = p;
			closedIdentity = new ActorPreparation(s, p);
			lastNativeCloseFrame = Time.frameCount;
			try
			{
				Clear(forced, rememberClose: true);
			}
			catch (Exception ex2)
			{
				LastError = ex2.ToString();
			}
			s.ReportFlow("equipment", forced ? "inventory close recovered after missing native footer" : "native inventory close completed", p.Index + 1);
			if (p.Index != 0)
			{
				s.Save(p);
			}
		}
	}

	internal void FinishDirectClose()
	{
		if (direct && closeRequested)
		{
			PlayerSlot playerSlot = Owner;
			Release();
			if (playerSlot != null && playerSlot.Index != 0)
			{
				s.Save(playerSlot);
			}
		}
	}

	internal void Tick()
	{
		if (owner == null)
		{
			RepairClosedOwner();
			return;
		}
		PlayerSlot playerSlot = Owner;
		if (playerSlot == null)
		{
			Clear();
			return;
		}
		if (!playerSlot.Connected || playerSlot.Down || playerSlot.Error.Length > 0)
		{
			RequestClose();
		}
		if (direct)
		{
			FinishDirectClose();
			return;
		}
		float unscaledTime = Time.unscaledTime;
		if (closing && CanRelease(unscaledTime, Time.frameCount) && NativeGraphIdle())
		{
			FinishNativeClose(playerSlot, forced: false);
			return;
		}
		if (closing || (opened && (object)activePane == null && unscaledTime - requestedAt >= 0.85f) || (!opened && CanRelease(unscaledTime, Time.frameCount)))
		{
			RequestClose();
		}
		if (closeRequested)
		{
			AdvanceClose(unscaledTime, CancelNativePane, RecoverNativeClose);
		}
	}

	internal void Release()
	{
		PlayerSlot playerSlot = Owner;
		try
		{
			if (playerSlot == null)
			{
				return;
			}
			OwnedRoutine[] array = playerSlot.Routines.ToArray();
			foreach (OwnedRoutine ownedRoutine in array)
			{
				if (ownedRoutine.Menu && ownedRoutine != OwnedRoutine.Executing)
				{
					try
					{
						ownedRoutine.Dispose();
					}
					catch (Exception ex)
					{
						LastError = ex.ToString();
						s.Status = "Inventario: error al liberar una animación. Captura el informe desde F8.";
					}
				}
			}
		}
		finally
		{
			try
			{
				using (s.Context.Enter(s.Primary))
				{
					ReleasePause();
				}
			}
			catch (Exception ex2)
			{
				LastError = ex2.ToString();
				s.Status = "Inventario: error al liberar su pausa. Captura el informe desde F8.";
			}
			finally
			{
				owner = null;
				Version++;
				root = null;
				members.Clear();
				crestPane = (crestDismissed = (direct = false));
				opened = (closing = (closeRequested = (nativeClosingNotified = false)));
				activePane = null;
				closeStarted = float.NaN;
				if (playerSlot != null)
				{
					playerSlot.Actions.ClearInputState();
					Array.Clear(playerSlot.Queue, 0, playerSlot.Queue.Length);
					playerSlot.ForceDreamRepress = true;
				}
			}
		}
	}

	internal void Clear()
	{
		Clear(keepPresentationHidden: false, rememberClose: false);
	}

	private static void ClearNativeInput(PlayerSlot p)
	{
		p.Data.isInventoryOpen = false;
		object obj = Blocker.Get();
		if (obj != null)
		{
			InputBlockers.Get(p.Hero)?.Remove(obj);
		}
	}

	private void Clear(bool keepPresentationHidden, bool rememberClose)
	{
		PlayerSlot playerSlot = Owner;
		try
		{
			if (playerSlot != null && !direct && (opened || playerSlot.Data.isInventoryOpen))
			{
				using (s.Context.Enter(playerSlot))
				{
					ClearNativeInput(playerSlot);
					return;
				}
			}
		}
		finally
		{
			try
			{
				Release();
			}
			finally
			{
				prepared = null;
				pendingPaneList = null;
				pendingPane = null;
				pendingPaneFrame = -1;
				if (!keepPresentationHidden)
				{
					RestoreNativePresentation();
				}
				if (!rememberClose)
				{
					restingMachine = null;
					restingState = null;
					closedIdentity = default;
					lastClosedOwner = null;
				}
			}
		}
	}
}
