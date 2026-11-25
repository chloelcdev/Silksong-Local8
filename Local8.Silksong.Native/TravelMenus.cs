using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using GlobalEnums;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class TravelMenus
{
	internal readonly struct PaneFooter
	{
		private readonly TravelMenus? menus;

		private readonly Activation? previous;

		private readonly Activation? entry;

		internal PaneFooter(TravelMenus menus, Activation? previous, Activation entry)
		{
			this.menus = menus;
			this.previous = previous;
			this.entry = entry;
		}

		internal void Finish()
		{
			if (menus != null)
			{
				menus.nativeFooter = previous;
				Activation? activation = entry;
				if (activation != null && !activation.Valid)
				{
					entry.Dispose();
				}
			}
		}
	}

	internal sealed class Activation : IDisposable
	{
		private readonly TravelMenus owner;

		private readonly FsmStateAction action;

		private readonly ActorPreparation primaryIdentity;

		private readonly ActorPreparation inputIdentity;

		private readonly HeroActions actions;

		private readonly bool detached = LocalSession.Active == null;

		private bool disposed;

		private bool cancelling;

		private bool opened;

		private bool nativeCloseStarted;

		private Func<bool>? departure;

		internal readonly PlayerSlot Initiator;

		internal readonly long Order;

		internal readonly HashSet<object> OwnedReaders = new HashSet<object>(ReferenceComparer<object>.Instance);

		internal readonly FsmState? State;

		internal Binding? binding;

		internal object? Map => binding?.Map;

		internal bool InNativeFooter => owner.nativeFooter == this;

		internal bool InputAllowed
		{
			get
			{
				if (!InNativeFooter && !nativeCloseStarted && !cancelling && Valid && inputIdentity.Current && Initiator.Actions == actions && Initiator.Requested && Initiator.Ready && !Initiator.Down && !Initiator.Suspended && Initiator.Connected && !Initiator.WaitingForExit && Initiator.Error.Length == 0)
				{
					return Initiator.Data.health > 0;
				}
				return false;
			}
		}

		private bool Current
		{
			get
			{
				if (!disposed && (LocalSession.Active == owner.s || (detached && LocalSession.Active == null)) && owner.active.TryGetValue(action, out Activation value) && value == this)
				{
					return primaryIdentity.Current;
				}
				return false;
			}
		}

		internal bool Valid
		{
			get
			{
				if (Current && (State == null || (State.Active && State == action.State)))
				{
					Binding? binding = this.binding;
					if (binding == null || binding.Current)
					{
						if (Map != null && !owner.backend.Active(Map))
						{
							if (InNativeFooter)
							{
								return owner.backend.MenuMapAlive(Map);
							}
							return false;
						}
						return true;
					}
				}
				return false;
			}
		}

		internal Activation(TravelMenus owner, FsmStateAction action, PlayerSlot initiator, long order)
		{
			this.owner = owner;
			this.action = action;
			State = action.State;
			primaryIdentity = new ActorPreparation(owner.s, owner.s.Primary);
			Initiator = initiator;
			inputIdentity = new ActorPreparation(owner.s, initiator);
			actions = initiator.Actions;
			Order = order;
		}

		internal bool Owns(object? target)
		{
			return action == target;
		}

		internal TravelMenuCancellation? CaptureCancellation<T>(FastTravelMapBase<T> map, Action<T> callback)
		{
			return TravelMenuCancellation.Capture(action, map, callback);
		}

		internal void Opened()
		{
			if (!InputAllowed || Map == null)
			{
				return;
			}
			Func<bool> func = owner.backend.MenuReadiness(Initiator);
			if (!InputAllowed)
			{
				return;
			}
			owner.Claim(this, Map);
			if (InputAllowed)
			{
				departure = func;
				opened = true;
				if (owner.s.FlowDiagnosticsEnabled)
				{
					Report("menu opened readers=" + OwnedReaders.Count);
				}
			}
		}

		internal bool SelectionAllowed(bool submit, UISelectionListItem item)
		{
			if (InputAllowed)
			{
				Binding? binding = this.binding;
				if (binding != null && binding.LocationPending && !owner.s.Context.IsTargetSelection)
				{
					PlayerSlot current = owner.s.Context.Current;
					if (current == null || current == Initiator)
					{
						NativeMenuInput menuInput = owner.s.MenuInput;
						if (menuInput == null || menuInput.Allows(Initiator))
						{
							if (!submit || (Map != null && owner.backend.MenuCancelItem(Map, item)))
							{
								return true;
							}
							if (opened)
							{
								Func<bool>? func = departure;
								if (func != null && func() && InputAllowed && owner.transports.CanConfirmMap(Initiator))
								{
									return true;
								}
							}
							owner.s.Status = "El grupo está ocupado. Termina las otras interacciones antes de confirmar el viaje.";
							return false;
						}
					}
				}
			}
			return false;
		}

		internal void SubscribeLocation<T>(FastTravelMapBase<T> map, Action<T> callback)
		{
			if (Current)
			{
				Bind(map).Location(callback);
			}
		}

		internal void SubscribeClose<T>(FastTravelMapBase<T> map, Action callback)
		{
			if (Current)
			{
				Bind(map).Close(callback);
			}
		}

		internal MapBinding<T> Bind<T>(FastTravelMapBase<T> map)
		{
			if (disposed)
			{
				throw new ObjectDisposedException("Activation");
			}
			if (binding == null)
			{
				binding = new MapBinding<T>(this, map);
			}
			if (binding is MapBinding<T> result && binding.Map == map)
			{
				return result;
			}
			Dispose();
			throw new InvalidOperationException("El mapa cambió durante el registro del menú de viaje.");
		}

		internal bool Admit(bool closing = false)
		{
			if (closing)
			{
				Activation nativeFooter = owner.nativeFooter;
				if (nativeFooter != null && nativeFooter != this && nativeFooter.Map == Map)
				{
					return false;
				}
			}
			if (Valid && (closing || InputAllowed))
			{
				return true;
			}
			if (!Valid)
			{
				Dispose();
			}
			else if (!InNativeFooter)
			{
				CancelInput();
			}
			return false;
		}

		internal bool BeginPaneClose()
		{
			if (!nativeCloseStarted && Valid)
			{
				Binding? binding = this.binding;
				if (binding != null && binding.ClosePending)
				{
					nativeCloseStarted = true;
					return true;
				}
			}
			return false;
		}

		internal void CancelInput()
		{
			if (disposed || cancelling || nativeCloseStarted)
			{
				return;
			}
			if (!Valid)
			{
				Dispose();
				return;
			}
			cancelling = true;
			object map = Map;
			if (map == null)
			{
				Dispose();
				return;
			}
			bool flag = false;
			try
			{
				using (owner.s.Context.Enter(owner.s.Primary))
				{
					binding?.CancelLocation();
					flag = true;
					if (!Valid)
					{
						Dispose();
					}
					else
					{
						owner.backend.CloseMenu(map);
					}
				}
			}
			catch (Exception ex)
			{
				owner.LastError = "No se pudo cancelar/cerrar el mapa del jugador " + (Initiator.Index + 1) + ": " + ex.GetBaseException().Message;
				if (!flag)
				{
					try
					{
						Dispose();
					}
					catch (Exception ex2)
					{
						throw new AggregateException("Travel cancellation cleanup failed.", ex, ex2);
					}
				}
				throw;
			}
		}

		internal void Track()
		{
			owner.transports.Track((Component)Map);
			if (Current && Map != null)
			{
				owner.Claim(this, Map);
			}
		}

		internal void Invoke(Action callback)
		{
			using (owner.s.Context.Enter(owner.s.Primary))
			{
				callback();
			}
		}

		internal bool ClosingDepartureAllowed()
		{
			if (owner.transports.CanConfirmMap(Initiator))
			{
				return true;
			}
			owner.s.Status = "Otro jugador ha iniciado una secuencia. Viaje cancelado; reabre el mapa para intentarlo de nuevo.";
			return false;
		}

		internal void Report(string stage)
		{
			if (owner.s.FlowDiagnosticsEnabled)
			{
				owner.s.ReportFlow("travel", stage + " map=" + Map?.GetType().Name + " activation=" + Order, Initiator.Index + 1);
			}
		}

		internal BellwayDeparture.Ticket? StartDeparture()
		{
			if (!(action is OpenFastTravelUI openFastTravelUI))
			{
				return null;
			}
			return owner.Departure.Arm(openFastTravelUI, Initiator);
		}

		internal void AbortDeparture(BellwayDeparture.Ticket? ticket)
		{
			if (ticket != null)
			{
				owner.Departure.Clear(ticket);
			}
		}

		internal void ClosingFailed(Exception error)
		{
			owner.LastError = "No se pudo cancelar o cerrar el viaje: " + error.GetBaseException().Message;
		}

		public void Dispose()
		{
			if (!disposed)
			{
				disposed = true;
				owner.Release(this);
				owner.Version++;
				if (owner.active.TryGetValue(action, out Activation value) && value == this)
				{
					owner.active.Remove(action);
					owner.snapshot = owner.active.Values.ToArray();
				}
				binding?.Dispose();
			}
		}
	}

	internal abstract class Binding : IDisposable
	{
		internal abstract object Map { get; }

		internal virtual bool Current => true;

		internal abstract bool LocationPending { get; }

		internal abstract bool ClosePending { get; }

		internal virtual void CancelLocation()
		{
		}

		public abstract void Dispose();
	}

	internal sealed class MapBinding<T> : Binding
	{
		private readonly Activation entry;

		private readonly FastTravelMapBase<T> map;

		private Action<T>? location;

		private Action<T>? wrappedLocation;

		private Action? close;

		private Action? wrappedClose;

		private bool hasLocation;

		private bool hasClose;

		private bool tracked;

		private bool deliveringLocation;

		private bool locationDelivered;

		private bool closing;

		private Action? requestedClose;

		private TravelMenuCancellation? cancellation;

		internal override object Map => map;

		internal override bool LocationPending => hasLocation;

		internal override bool ClosePending => hasClose;

		internal override bool Current => cancellation?.Current ?? true;

		internal MapBinding(Activation entry, FastTravelMapBase<T> map)
		{
			this.entry = entry;
			this.map = map;
		}

		private void Track()
		{
			if (!tracked)
			{
				tracked = true;
				entry.Track();
			}
		}

		internal void Location(Action<T> callback)
		{
			RemoveLocation();
			location = callback;
			cancellation = entry.CaptureCancellation(map, callback);
			locationDelivered = false;
			Action<T> wrapped = null;
			wrapped = (T value) =>
			{
				if (!hasLocation || (object)wrappedLocation != wrapped || !entry.Admit())
				{
					return;
				}
				Action<T> target = location;
				RemoveLocation();
				locationDelivered = true;
				deliveringLocation = true;
				try
				{
					entry.Invoke(() =>
					{
						target(value);
					});
					Activation activation = entry;
					T val = value;
					activation.Report("destination=" + val);
				}
				catch
				{
					entry.Dispose();
					throw;
				}
				finally
				{
					deliveringLocation = false;
					DeliverClose();
				}
			};
			wrappedLocation = wrapped;
			hasLocation = true;
			try
			{
				map.LocationConfirmed += wrapped;
				Track();
			}
			catch
			{
				entry.Dispose();
				throw;
			}
		}

		internal void Close(Action callback)
		{
			RemoveClose();
			close = callback;
			Action wrapped = null;
			wrapped = () =>
			{
				if (hasClose && (object)wrappedClose == wrapped && entry.Admit(closing: true))
				{
					requestedClose = wrapped;
					DeliverClose();
				}
			};
			wrappedClose = wrapped;
			hasClose = true;
			try
			{
				map.PaneClosed += wrapped;
				Track();
			}
			catch
			{
				entry.Dispose();
				throw;
			}
		}

		private void DeliverClose()
		{
			if (deliveringLocation || closing || requestedClose == null || (object)requestedClose != wrappedClose || !hasClose || !entry.Admit(closing: true))
			{
				return;
			}
			closing = true;
			BellwayDeparture.Ticket ticket = null;
			try
			{
				if (locationDelivered)
				{
					TravelMenuCancellation? travelMenuCancellation = cancellation;
					if (travelMenuCancellation != null && travelMenuCancellation.HasDestination && !entry.ClosingDepartureAllowed())
					{
						entry.Invoke(cancellation.Cancel);
					}
				}
				if (!hasClose || (object)requestedClose != wrappedClose || !entry.Admit(closing: true))
				{
					return;
				}
				Action callback = close;
				if (locationDelivered)
				{
					TravelMenuCancellation? travelMenuCancellation2 = cancellation;
					if (travelMenuCancellation2 != null && travelMenuCancellation2.HasDestination)
					{
						ticket = entry.StartDeparture();
					}
				}
				entry.Report("pane closed; delivering native event");
				entry.Dispose();
				entry.Invoke(callback);
			}
			catch (Exception error)
			{
				entry.AbortDeparture(ticket);
				entry.ClosingFailed(error);
				entry.Dispose();
				throw;
			}
		}

		private void RemoveLocation()
		{
			if (hasLocation)
			{
				hasLocation = false;
				map.LocationConfirmed -= wrappedLocation;
				wrappedLocation = null;
				location = null;
			}
		}

		private void RemoveClose()
		{
			requestedClose = null;
			if (hasClose)
			{
				hasClose = false;
				map.PaneClosed -= wrappedClose;
				wrappedClose = null;
				close = null;
			}
		}

		internal override void CancelLocation()
		{
			if (hasLocation)
			{
				RemoveLocation();
				cancellation?.Cancel();
			}
		}

		public override void Dispose()
		{
			RemoveLocation();
			RemoveClose();
		}
	}

	private readonly LocalSession s;

	private readonly PartyTransports transports;

	private readonly TransportBackend backend;

	private readonly Dictionary<FsmStateAction, Activation> active = new Dictionary<FsmStateAction, Activation>(ReferenceComparer<FsmStateAction>.Instance);

	private Activation[] snapshot = Array.Empty<Activation>();

	private readonly Dictionary<object, Activation> readers = new Dictionary<object, Activation>(ReferenceComparer<object>.Instance);

	private readonly ConditionalWeakTable<object, object> selectionItems = new ConditionalWeakTable<object, object>();

	private static readonly object KnownItem = new object();

	private Activation? nativeFooter;

	internal readonly BellwayDeparture Departure;

	internal string LastError = "";

	internal long Version { get; private set; }

	internal TravelMenus(LocalSession s, PartyTransports transports, TransportBackend backend)
	{
		this.s = s;
		this.transports = transports;
		this.backend = backend;
		Departure = new BellwayDeparture(s, transports.CanConfirmMap, backend.DepartBellway, null, null, () => s.Manager.IsInSceneTransition || s.Manager.GameState == GameState.EXITING_LEVEL);
	}

	internal Activation Begin(FsmStateAction action, PlayerSlot? initiator = null)
	{
		End(action);
		Activation activation = new Activation(this, action, initiator ?? s.InteractionRouting?.For(action.Fsm) ?? s.Primary, ++Version);
		active.Add(action, activation);
		snapshot = active.Values.ToArray();
		return activation;
	}

	internal PlayerSlot? OpeningSource(FsmStateAction action, out bool rejected)
	{
		PlayerSlot playerSlot = backend.MenuSource(action.Fsm, out var retired);
		if (retired)
		{
			rejected = true;
			return null;
		}
		PlayerSlot playerSlot2 = ((playerSlot == null) ? s.InteractionRouting?.For(action.Fsm) : s.InteractionRouting?.BoundFor(action.Fsm));
		rejected = playerSlot != null && playerSlot2 != null && playerSlot != playerSlot2;
		return playerSlot ?? playerSlot2;
	}

	internal bool KnownItemReader(object target)
	{
		object value;
		return selectionItems.TryGetValue(target, out value);
	}

	internal Activation? Input(object? target)
	{
		if (target == null || !readers.TryGetValue(target, out Activation value))
		{
			return null;
		}
		return value;
	}

	internal PlayerSlot? For(object? target)
	{
		Activation activation = Input(target);
		if (activation == null || !activation.InputAllowed)
		{
			return null;
		}
		return activation.Initiator;
	}

	internal bool InputFor(PlayerSlot p)
	{
		Activation[] array = snapshot;
		foreach (Activation activation in array)
		{
			if (activation.Initiator == p && activation.InputAllowed && activation.OwnedReaders.Count > 0)
			{
				return true;
			}
		}
		return false;
	}

	internal void Retire(PlayerSlot p)
	{
		Activation[] array = snapshot;
		foreach (Activation activation in array)
		{
			if (activation.Initiator == p || p == s.Primary)
			{
				activation.CancelInput();
			}
		}
	}

	private void Claim(Activation entry, object map)
	{
		foreach (object item in backend.MenuReaders(map))
		{
			if (!entry.Valid)
			{
				break;
			}
			if (readers.TryGetValue(item, out Activation value) && value != entry)
			{
				if (value.Order > entry.Order)
				{
					entry.Dispose();
					break;
				}
				value.Dispose();
				if (!entry.Valid)
				{
					break;
				}
				if (readers.TryGetValue(item, out Activation value2) && value2 != entry)
				{
					entry.Dispose();
					break;
				}
			}
			readers[item] = entry;
			entry.OwnedReaders.Add(item);
			if (item is UISelectionListItem && !selectionItems.TryGetValue(item, out object _))
			{
				selectionItems.Add(item, KnownItem);
			}
		}
	}

	private void Release(Activation entry)
	{
		foreach (object ownedReader in entry.OwnedReaders)
		{
			if (readers.TryGetValue(ownedReader, out Activation value) && value == entry)
			{
				readers.Remove(ownedReader);
			}
		}
		entry.OwnedReaders.Clear();
	}

	internal void End(FsmStateAction action)
	{
		if (active.TryGetValue(action, out Activation value))
		{
			value.Dispose();
		}
	}

	internal void EndState(FsmState state)
	{
		Activation[] array = snapshot;
		foreach (Activation activation in array)
		{
			if (activation.State == state)
			{
				activation.Dispose();
			}
		}
	}

	internal void Disable(object map)
	{
		Activation[] array = snapshot;
		foreach (Activation activation in array)
		{
			if (activation.Map == map && !activation.InNativeFooter)
			{
				activation.Dispose();
			}
		}
	}

	internal void Tick()
	{
		Activation[] array = snapshot;
		foreach (Activation activation in array)
		{
			if (!activation.Valid)
			{
				activation.Dispose();
			}
			else if (!activation.InNativeFooter && !activation.InputAllowed)
			{
				activation.CancelInput();
			}
		}
	}

	internal Activation? PaneOwner(InventoryPaneStandalone pane)
	{
		Activation activation = Input(pane);
		object obj = activation?.Map;
		if (obj == null || backend.MenuPane(obj) != pane)
		{
			return null;
		}
		return activation;
	}

	internal PaneFooter EnterPaneFooter(InventoryPaneStandalone pane)
	{
		Activation activation = PaneOwner(pane);
		if (activation != null && activation.Valid)
		{
			Binding? binding = activation.binding;
			if (binding != null && binding.ClosePending)
			{
				PaneFooter result = new PaneFooter(this, nativeFooter, activation);
				nativeFooter = activation;
				return result;
			}
		}
		return default;
	}

	internal void Clear()
	{
		Departure.Clear();
		Activation[] array = snapshot;
		for (int i = 0; i < array.Length; i++)
		{
			array[i].Dispose();
		}
	}

	internal object Snapshot()
	{
		return new
		{
			active = active.Count,
			readers = readers.Count,
			version = Version,
			error = LastError,
			pendingLocations = active.Values.Count((Activation e) => e.binding?.LocationPending ?? false),
			pendingCloses = active.Values.Count((Activation e) => e.binding?.ClosePending ?? false)
		};
	}
}
