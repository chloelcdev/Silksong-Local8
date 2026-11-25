using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using GlobalEnums;
using InControl;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyLobby : IDisposable
{
	internal sealed class Seat
	{
		internal readonly ConfigEntry<bool> Selected;

		internal readonly ConfigEntry<string> Kind;

		internal HeroActions? Actions;

		internal InputDevice? Device;

		internal bool Admitted;

		internal string Error = "";

		internal Seat(ConfigFile config, int index)
		{
			Selected = config.Bind("Lobby", "Player" + (index + 1), defaultValue: false, "Preparar esta plaza antes de cargar una partida.");
			Kind = config.Bind("Lobby", "Input" + (index + 1), "keyboard", "keyboard o controller; un mando nuevo se confirma manualmente.");
		}
	}

	private sealed class NativeBackend : LobbyBackend
	{
		private GameManager? warmed;

		private bool loading;

		private readonly LocalSession s;

		internal override HeroActions? PrimaryActions
		{
			get
			{
				if (s.Bound)
				{
					return s.Primary.Actions;
				}
				GameManager unsafeInstance = GameManager.UnsafeInstance;
				if (!unsafeInstance || !unsafeInstance.inputHandler)
				{
					return null;
				}
				return unsafeInstance.inputHandler.inputActions;
			}
		}

		internal override bool CanBind
		{
			get
			{
				GameManager unsafeInstance = GameManager.UnsafeInstance;
				HeroController unsafeInstance2 = HeroController.UnsafeInstance;
				if ((bool)unsafeInstance && (bool)unsafeInstance2 && unsafeInstance2.playerData != null && unsafeInstance.HasFinishedEnteringScene && unsafeInstance.IsGameplayScene() && !unsafeInstance.IsInSceneTransition && (bool)unsafeInstance.inputHandler)
				{
					return ManagerSingleton<ToolItemManager>.UnsafeInstance;
				}
				return false;
			}
		}

		internal override IReadOnlyList<InputDevice> Devices => InputManager.Devices;

		internal override bool MayReadStarts
		{
			get
			{
				if (Application.isFocused)
				{
					if (!s.PanelOpen)
					{
						if (!s.Bound)
						{
							if (CanBind)
							{
								return GameManager.UnsafeInstance.GameState == GameState.PLAYING;
							}
							return false;
						}
						return s.GameplayAllowed;
					}
					return true;
				}
				return false;
			}
		}

		internal override bool CanAdmit => s.GuestEntryAllowed;

		internal NativeBackend(LocalSession s)
		{
			this.s = s;
		}

		internal override void Warm()
		{
			GameManager unsafeInstance = GameManager.UnsafeInstance;
			if (!unsafeInstance || (unsafeInstance.GameState != GameState.LOADING && unsafeInstance.GameState != GameState.ENTERING_LEVEL))
			{
				loading = false;
			}
			else if (!loading || (object)unsafeInstance != warmed)
			{
				unsafeInstance.LoadHeroPrefab();
				warmed = unsafeInstance;
				loading = true;
				s.Trace?.Record("lobby", "native hero prefab requested during load");
			}
		}

		internal override void Bind()
		{
			s.EnsureBound();
		}

		internal override void Join(int index, InputDevice device)
		{
			s.Join(index, device);
		}
	}

	private readonly LocalSession s;

	private readonly LobbyBackend backend;

	private readonly Seat[] seats = new Seat[8];

	private HeroActions? primary;

	private InputDevice? originalPrimary;

	private InputDevice? selectedPrimary;

	private InputDevice? automaticPrimary;

	private InputDevice? lastAppliedPrimary;

	private bool primaryPinned;

	private int nextEarlyBind;

	private bool appliedPrimary;

	private readonly HashSet<InputDevice> exclusions = new HashSet<InputDevice>();

	private readonly List<InputDevice> obsoleteExclusions = new List<InputDevice>(8);

	internal int PreferredJoinSeat = -1;

	internal HeroActions? PrimaryActions => backend.PrimaryActions;

	internal bool PrimaryPinned => primaryPinned;

	internal InputDevice? PrimaryReservation
	{
		get
		{
			if (!primaryPinned)
			{
				return automaticPrimary;
			}
			return selectedPrimary;
		}
	}

	internal bool PrimaryPadDisconnected
	{
		get
		{
			InputDevice primaryReservation = PrimaryReservation;
			if (primaryReservation != null && primaryReservation != InputDevice.Null)
			{
				return !primaryReservation.IsAttached;
			}
			return false;
		}
	}

	internal int Count => 1 + seats.Skip(1).Count((Seat x) => x.Selected.Value);

	internal PartyLobby(LocalSession session, ConfigFile config, LobbyBackend? backend = null)
	{
		s = session;
		this.backend = backend ?? new NativeBackend(session);
		for (int i = 1; i < 8; i++)
		{
			seats[i] = new Seat(config, i);
		}
	}

	internal bool Has(int index)
	{
		if (index > 0)
		{
			return seats[index].Selected.Value;
		}
		return false;
	}

	internal Seat Get(int index)
	{
		if (index <= 0 || index >= 8)
		{
			throw new ArgumentOutOfRangeException("index");
		}
		return seats[index];
	}

	internal string State(int index)
	{
		Seat seat = Get(index);
		if (seat.Selected.Value)
		{
			if (seat.Error.Length <= 0)
			{
				if (seat.Device != null)
				{
					if (seat.Device == InputDevice.Null || seat.Device.IsAttached)
					{
						return "Preparado";
					}
					return "Sin conexión";
				}
				return "Selecciona un mando";
			}
			return seat.Error;
		}
		return "Libre";
	}

	internal bool Reserved(InputDevice device, int except = -1)
	{
		for (int i = 1; i < 8; i++)
		{
			if (i != except && Has(i) && seats[i].Device == device)
			{
				return true;
			}
		}
		return false;
	}

	internal IEnumerable<(int Index, HeroActions Actions)> Inputs()
	{
		HeroActions primaryActions = PrimaryActions;
		if (primaryActions != null)
		{
			yield return (Index: 0, Actions: primaryActions);
		}
		for (int i = 1; i < 8; i++)
		{
			if (Has(i))
			{
				HeroActions actions = seats[i].Actions;
				if (actions != null)
				{
					yield return (Index: i, Actions: actions);
				}
			}
		}
	}

	internal void Select(int index, InputDevice? device = null)
	{
		if (s.Bound)
		{
			throw new InvalidOperationException("La partida ya está cargada. Usa Unirse para añadir un cuerpo.");
		}
		Seat seat = Get(index);
		if (device == null)
		{
			device = InputDevice.Null;
		}
		if (device != InputDevice.Null && (!device.IsAttached || Reserved(device, index) || PrimaryReservation == device || PrimaryActions?.Device == device))
		{
			throw new InvalidOperationException("Conecta un mando libre que no esté asignado a P1.");
		}
		HeroActions actions = s.Controls.ForJoin(index, device != InputDevice.Null, device);
		HeroActions? actions2 = seat.Actions;
		seat.Actions = actions;
		seat.Device = device;
		seat.Admitted = false;
		seat.Error = "";
		seat.Kind.Value = ((device == InputDevice.Null) ? "keyboard" : "controller");
		seat.Selected.Value = true;
		actions2?.Destroy();
		Reserve();
		s.Status = "Plaza preparada para cargar con el grupo.";
		s.Trace?.Record("lobby", "selected " + seat.Kind.Value, index + 1);
		s.FlushConfig();
	}

	internal void Remove(int index)
	{
		Seat seat = Get(index);
		seat.Selected.Value = false;
		seat.Admitted = false;
		seat.Error = "";
		HeroActions actions = seat.Actions;
		seat.Actions = null;
		seat.Device = null;
		actions?.Destroy();
		Reserve();
		s.Trace?.Record("lobby", "removed", index + 1);
		s.FlushConfig();
	}

	internal void Joined(int index, InputDevice device)
	{
		if (Has(index))
		{
			Seat seat = Get(index);
			seat.Device = device;
			if (seat.Actions != null)
			{
				seat.Actions.Device = device;
				seat.Actions.ClearInputState();
			}
			seat.Kind.Value = ((device == InputDevice.Null) ? "keyboard" : "controller");
			seat.Admitted = true;
			seat.Error = "";
			Reserve();
		}
	}

	internal void Edited(int index, string saved, bool controller)
	{
		if (index >= 1 && Has(index))
		{
			Seat seat = Get(index);
			if (seat.Actions != null && controller == (seat.Device != InputDevice.Null))
			{
				seat.Actions.Load(saved);
				seat.Actions.Enabled = false;
				seat.Actions.ClearInputState();
				seat.Error = "";
			}
		}
	}

	internal void SelectPrimary(InputDevice? device)
	{
		if (s.Bound && !s.PanelOpen)
		{
			throw new InvalidOperationException("Abre F8 para seleccionar el dispositivo de P1.");
		}
		if (device != null && device != InputDevice.Null && (!device.IsAttached || Reserved(device) || s.Slots.Any((PlayerSlot x) => x.Index != 0 && (x.Requested || x.ExitPending) && x.Device == device)))
		{
			throw new InvalidOperationException("Ese mando no está disponible para P1.");
		}
		selectedPrimary = device;
		automaticPrimary = null;
		primaryPinned = device != null;
		Reserve();
		s.Status = "Dispositivo de P1 preparado.";
		if (s.Bound)
		{
			PartyControllers.ClearOwnInput(s.Primary);
		}
	}

	private void RestorePrimary()
	{
		if (primary != null)
		{
			foreach (InputDevice exclusion in exclusions)
			{
				primary.ExcludeDevices.Remove(exclusion);
			}
			if (appliedPrimary && primary.Device == lastAppliedPrimary)
			{
				primary.Device = originalPrimary;
			}
		}
		exclusions.Clear();
		primary = null;
		appliedPrimary = false;
	}

	private void Reserve()
	{
		HeroActions primaryActions = PrimaryActions;
		if (primary != primaryActions)
		{
			RestorePrimary();
			primary = primaryActions;
			originalPrimary = primaryActions?.Device;
		}
		if (primary == null)
		{
			return;
		}
		RefreshPrimary(primary);
		foreach (InputDevice exclusion in exclusions)
		{
			if (!Reserved(exclusion))
			{
				obsoleteExclusions.Add(exclusion);
			}
		}
		foreach (InputDevice obsoleteExclusion in obsoleteExclusions)
		{
			primary.ExcludeDevices.Remove(obsoleteExclusion);
			exclusions.Remove(obsoleteExclusion);
		}
		obsoleteExclusions.Clear();
		for (int i = 1; i < 8; i++)
		{
			if (Has(i) && !seats[i].Admitted)
			{
				InputDevice device = seats[i].Device;
				if (device != null && device != InputDevice.Null && !primary.ExcludeDevices.Contains(device))
				{
					primary.ExcludeDevices.Add(device);
					exclusions.Add(device);
				}
			}
		}
	}

	internal void RefreshPrimary(PlayerActionSet reader)
	{
		if (primary != reader)
		{
			return;
		}
		if (!primaryPinned && !s.Bound && !s.PanelOpen && !backend.CanBind)
		{
			if (appliedPrimary && reader.Device == lastAppliedPrimary)
			{
				reader.Device = originalPrimary;
			}
			appliedPrimary = false;
			return;
		}
		if (!primaryPinned && automaticPrimary == null)
		{
			if (AvailablePrimary(originalPrimary))
			{
				automaticPrimary = originalPrimary;
			}
			else
			{
				foreach (InputDevice device in backend.Devices)
				{
					if (AvailablePrimary(device) && !StartControl(device, held: true) && !PartyControllers.IsNeutral(device))
					{
						automaticPrimary = device;
						break;
					}
				}
			}
		}
		InputDevice primaryReservation = PrimaryReservation;
		InputDevice inputDevice = (AvailablePrimary(primaryReservation) ? primaryReservation : InputDevice.Null);
		if (reader.Device != inputDevice)
		{
			reader.Device = inputDevice;
			if (s.Bound && reader == s.Primary.Actions)
			{
				PartyControllers.ClearOwnInput(s.Primary);
			}
			else
			{
				reader.ClearInputState();
			}
		}
		lastAppliedPrimary = inputDevice;
		appliedPrimary = true;
	}

	private bool AvailablePrimary(InputDevice? device)
	{
		if (device != null && device != InputDevice.Null && device.IsAttached && !device.Passive)
		{
			HeroActions? heroActions = primary;
			if (heroActions == null || !heroActions.ExcludeDevices.Contains(device))
			{
				return !GuestReserved(device);
			}
		}
		return false;
	}

	private bool GuestReserved(InputDevice device)
	{
		if (Reserved(device))
		{
			return true;
		}
		for (int i = 1; i < s.Slots.Length; i++)
		{
			PlayerSlot playerSlot = s.Slots[i];
			if ((playerSlot.Requested || playerSlot.ExitPending) && playerSlot.Device == device)
			{
				return true;
			}
		}
		return false;
	}

	internal bool JoinFromStart(InputDevice device)
	{
		if (device.IsAttached && !device.Passive && device != InputDevice.Null && !GuestReserved(device) && PrimaryReservation != device && PrimaryActions?.Device != device)
		{
			HeroActions? primaryActions = PrimaryActions;
			if (primaryActions == null || !primaryActions.ExcludeDevices.Contains(device))
			{
				int i = PreferredJoinSeat;
				if (!Free(i))
				{
					for (i = 1; i < seats.Length && !Free(i); i++)
					{
					}
				}
				if (i >= seats.Length)
				{
					return false;
				}
				if (s.Bound)
				{
					backend.Join(i, device);
				}
				else
				{
					Select(i, device);
				}
				s.ReportFlow("input", "reserved free seat with controller Start", i + 1);
				return true;
			}
		}
		return false;
		bool Free(int num)
		{
			if (num > 0 && num < seats.Length && !s.Slots[num].Requested && !s.Slots[num].ExitPending)
			{
				if (Has(num))
				{
					if (seats[num].Kind.Value == "controller")
					{
						if (seats[num].Device != null)
						{
							return !seats[num].Device.IsAttached;
						}
						return true;
					}
					return false;
				}
				return true;
			}
			return false;
		}
	}

	// XInput pads report Start as Menu (and Back as View); native profiles use Start; other pads use
	// Options/Pause/Plus. Checking only Start meant press-Start-to-join never fired on Xbox pads.
	private static readonly InputControlType[] StartControls = new InputControlType[5]
	{
		InputControlType.Start,
		InputControlType.Menu,
		InputControlType.Options,
		InputControlType.Pause,
		InputControlType.Plus
	};

	internal static bool StartControl(InputDevice device, bool held)
	{
		foreach (InputControlType type in StartControls)
		{
			InputControl control = device.GetControl(type);
			if (control != null && (held ? control.IsPressed : control.WasPressed))
			{
				return true;
			}
		}
		return false;
	}

	private void PollControllerStarts()
	{
		if (!backend.MayReadStarts)
		{
			return;
		}
		foreach (InputDevice device in backend.Devices)
		{
			if (device.IsAttached && StartControl(device, held: false))
			{
				try
				{
					JoinFromStart(device);
				}
				catch (InvalidOperationException ex)
				{
					s.Status = ex.Message;
				}
			}
		}
	}

	internal void Tick()
	{
		if (!s.Bound)
		{
			foreach (Seat item in seats.Skip(1))
			{
				item.Admitted = false;
			}
		}
		for (int i = 1; i < 8; i++)
		{
			Seat seat = seats[i];
			if (Has(i) && seat.Actions == null && !(seat.Kind.Value != "keyboard"))
			{
				try
				{
					seat.Actions = s.Controls.ForJoin(i, controller: false);
					seat.Device = InputDevice.Null;
					seat.Error = "";
				}
				catch (Exception ex)
				{
					seat.Error = ex.GetBaseException().Message;
				}
			}
		}
		Reserve();
		PollControllerStarts();
		if (s.PanelOpen)
		{
			return;
		}
		if (seats.Skip(1).Any((Seat e) => e.Selected.Value))
		{
			backend.Warm();
		}
		// Binding installs ~3400 Harmony patches in one frame (several seconds). Doing it the moment a
		// save is playable keeps that hitch at load time instead of freezing the game when P2 joins.
		if (!s.Bound && s.Settings.PrepareOnLoad.Value && backend.CanBind && GameManager.UnsafeInstance && GameManager.UnsafeInstance.GameState == GameState.PLAYING && Time.frameCount >= nextEarlyBind)
		{
			nextEarlyBind = Time.frameCount + 600;
			try
			{
				backend.Bind();
				if (s.Bound)
				{
					s.Trace?.Record("lobby", "campaign bound at load");
				}
			}
			catch (Exception ex)
			{
				s.ReportFlow("lobby", "early bind failed: " + ex.GetBaseException().Message);
			}
		}
		if (!seats.Skip(1).Any((Seat e) => e.Selected.Value && !e.Admitted))
		{
			return;
		}
		if (!s.Bound)
		{
			if (!backend.CanBind)
			{
				return;
			}
			backend.Bind();
			if (!s.Bound)
			{
				return;
			}
			s.Trace?.Record("lobby", "campaign bound");
		}
		if (!backend.CanAdmit)
		{
			return;
		}
		for (int num = 1; num < 8; num++)
		{
			Seat seat2 = seats[num];
			if (!Has(num) || seat2.Admitted || seat2.Error.Length > 0 || seat2.Device == null || (seat2.Device != InputDevice.Null && !seat2.Device.IsAttached))
			{
				continue;
			}
			if (s.Slots[num].Requested)
			{
				seat2.Admitted = true;
				continue;
			}
			bool flag = exclusions.Remove(seat2.Device);
			if (flag)
			{
				primary?.ExcludeDevices.Remove(seat2.Device);
			}
			try
			{
				backend.Join(num, seat2.Device);
				seat2.Admitted = s.Slots[num].Requested;
				seat2.Error = "";
				s.Trace?.Record("lobby", "admitted", num + 1);
			}
			catch (InvalidOperationException ex2)
			{
				seat2.Error = ex2.Message;
				s.Status = seat2.Error;
				s.Trace?.Record("lobby", "admission deferred: " + seat2.Error, num + 1);
			}
			finally
			{
				if ((!seat2.Admitted & flag) && primary != null && !primary.ExcludeDevices.Contains(seat2.Device))
				{
					primary.ExcludeDevices.Add(seat2.Device);
					exclusions.Add(seat2.Device);
				}
			}
		}
	}

	internal object Snapshot()
	{
		return new
		{
			selected = Count,
			players = (from i in Enumerable.Range(1, 7)
				select new
				{
					player = i + 1,
					selected = Has(i),
					kind = seats[i].Kind.Value,
					device = seats[i].Device?.Name,
					admitted = seats[i].Admitted,
					error = seats[i].Error
				}).ToArray()
		};
	}

	public void Dispose()
	{
		RoutineErrors routineErrors = default;
		try
		{
			RestorePrimary();
		}
		catch (Exception error)
		{
			routineErrors.Add(error);
		}
		foreach (Seat item in seats.Skip(1))
		{
			HeroActions actions = item.Actions;
			item.Actions = null;
			try
			{
				actions?.Destroy();
			}
			catch (Exception error2)
			{
				routineErrors.Add(error2);
			}
		}
		routineErrors.Throw("Lobby input cleanup failed.");
	}
}
