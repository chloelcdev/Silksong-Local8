using System;
using System.Collections.ObjectModel;
using System.Linq;
using InControl;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class BindingEditor : IDisposable
{
	private readonly LocalSession s;

	internal readonly int Index;

	internal readonly bool Controller;

	internal readonly HeroActions Draft;

	internal readonly PlayerAction[] Actions;

	internal string Status = "Selecciona una casilla y pulsa una tecla, botón de ratón o mando.";

	internal bool Dirty;

	internal int WaitingAction = -1;

	internal int WaitingCell = -1;

	private float armAt;

	private bool armed;

	private bool disposed;

	internal BindingEditor(LocalSession s, int index, bool controller)
	{
		BindingEditor bindingEditor = this;
		this.s = s;
		Index = index;
		Controller = controller;
		PlayerSlot playerSlot = s.Slots[index];
		object obj;
		if (!s.Bound)
		{
			PartyLobby lobby = s.Lobby;
			if (lobby != null && lobby.Has(index))
			{
				obj = s.Lobby.Get(index).Device;
				goto IL_00b6;
			}
		}
		obj = null;
		goto IL_00b6;
		IL_00b6:
		InputDevice inputDevice = (InputDevice)obj;
		InputDevice device = ((controller && inputDevice != null) ? inputDevice : ((controller && playerSlot.Device != InputDevice.Null) ? playerSlot.Device : (controller ? (InputManager.Devices.FirstOrDefault((InputDevice d) =>
		{
			if (d.IsAttached && !s.Slots.Any((PlayerSlot x) => x.Requested && x.Device == d))
			{
				PartyLobby lobby2 = s.Lobby;
				if (lobby2 == null || !lobby2.Reserved(d, index))
				{
					return s.Lobby?.PrimaryActions?.Device != d;
				}
			}
			return false;
		}) ?? InputDevice.Null) : InputDevice.Null)));
		Draft = s.Controls.Draft(index, controller, device);
		Actions = LocalControls.Actions(Draft);
		Draft.ListenOptions = new BindingListenOptions
		{
			IncludeKeys = !controller,
			IncludeMouseButtons = !controller,
			IncludeControllers = controller,
			IncludeNonStandardControls = false,
			IncludeModifiersAsFirstClassKeys = true,
			MaxAllowedBindings = 2u,
			AllowDuplicateBindingsPerSet = false,
			RejectRedundantBindings = true
		};
		Draft.ListenOptions.OnBindingFound = (PlayerAction action, BindingSource binding) =>
		{
			string text = s.Controls.CheckCandidate(bindingEditor.Index, bindingEditor.Draft, action, binding, bindingEditor.Controller);
			if (text == null)
			{
				return true;
			}
			bindingEditor.Status = text;
			return false;
		};
		Draft.ListenOptions.OnBindingAdded = (PlayerAction _, BindingSource __) =>
		{
			bindingEditor.Dirty = true;
			bindingEditor.WaitingAction = (bindingEditor.WaitingCell = -1);
			bindingEditor.armed = false;
			bindingEditor.Status = "Asignación preparada. Pulsa Aplicar cambios para guardarla.";
		};
		Draft.ListenOptions.OnBindingRejected = (PlayerAction _, BindingSource __, BindingSourceRejectionType ___) =>
		{
			bindingEditor.Status = "Ese control ya está asignado. Elige otro.";
		};
	}

	internal void Listen(int action, int cell)
	{
		CancelListen();
		WaitingAction = action;
		WaitingCell = cell;
		armAt = Time.unscaledTime + 0.15f;
		Status = "Suelta el botón y pulsa el nuevo control. Escape cancela.";
	}

	internal void Tick()
	{
		if (WaitingAction >= 0 && !armed && !(Time.unscaledTime < armAt) && !Input.anyKey)
		{
			PlayerAction obj = Actions[WaitingAction];
			ReadOnlyCollection<BindingSource> unfilteredBindings = obj.UnfilteredBindings;
			obj.ListenForBindingReplacing((WaitingCell < unfilteredBindings.Count) ? unfilteredBindings[WaitingCell] : null);
			armed = true;
		}
	}

	internal void CancelListen()
	{
		PlayerAction[] actions = Actions;
		for (int i = 0; i < actions.Length; i++)
		{
			actions[i].StopListeningForBinding();
		}
		WaitingAction = (WaitingCell = -1);
		armed = false;
	}

	internal void Clear(int action)
	{
		CancelListen();
		Actions[action].ClearBindings();
		Dirty = true;
		Status = "Acción vaciada. Aplica los cambios para guardar.";
	}

	internal void Defaults()
	{
		CancelListen();
		PlayerSlot playerSlot = s.Slots[Index];
		HeroActions heroActions = s.Controls.Draft(Index, Controller, playerSlot.Device, defaults: true);
		try
		{
			Draft.Load(heroActions.Save());
		}
		finally
		{
			heroActions.Destroy();
		}
		Dirty = true;
		Status = "Perfil base preparado; aún no se ha guardado.";
	}

	internal void CopyPrimary()
	{
		CancelListen();
		PlayerAction[] array = LocalControls.Actions(s.Primary.Actions);
		for (int i = 0; i < array.Length; i++)
		{
			if (i == 11)
			{
				continue;
			}
			Actions[i].ClearBindings();
			foreach (BindingSource unfilteredBinding in array[i].UnfilteredBindings)
			{
				if (Controller && unfilteredBinding is DeviceBindingSource deviceBindingSource)
				{
					Actions[i].AddBinding(new DeviceBindingSource(deviceBindingSource.Control));
				}
				else if (!Controller && unfilteredBinding is KeyBindingSource keyBindingSource)
				{
					Actions[i].AddBinding(new KeyBindingSource(keyBindingSource.Control));
				}
				else if (!Controller && unfilteredBinding is MouseBindingSource mouseBindingSource)
				{
					Actions[i].AddBinding(new MouseBindingSource(mouseBindingSource.Control));
				}
			}
		}
		Dirty = true;
		Status = "Copia preparada. Revisa los conflictos antes de aplicar.";
	}

	internal void Free()
	{
		CancelListen();
		s.Controls.FillFree(Index, Draft);
		Dirty = true;
		Status = "Teclas libres preparadas; revisa y aplica.";
	}

	internal void Apply()
	{
		CancelListen();
		s.Controls.Apply(Index, Draft, Controller);
		Dirty = false;
		Status = "Controles guardados. Puedes cerrar F8 y seguir jugando.";
	}

	public void Dispose()
	{
		if (disposed)
		{
			return;
		}
		disposed = true;
		try
		{
			CancelListen();
		}
		finally
		{
			Draft.Destroy();
		}
	}
}
