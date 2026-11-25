using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using InControl;

namespace Local8.Silksong.Native;

internal static class PartyControllers
{
	private sealed class JoystickRefresh
	{
		internal string[] Before = Array.Empty<string>();
	}

	private static readonly ConditionalWeakTable<UnityInputDeviceManager, JoystickRefresh> Joysticks = new ConditionalWeakTable<UnityInputDeviceManager, JoystickRefresh>();

	private static readonly FieldAccess.InstanceField<UnityInputDeviceManager, string[]> Names = FieldAccess.Instance<UnityInputDeviceManager, string[]>("joystickNames");

	private static readonly FieldAccess.InstanceField<UnityInputDeviceManager, List<InputDevice>> LegacyDevices = FieldAccess.Instance<UnityInputDeviceManager, List<InputDevice>>("devices");

	private static readonly Action<UnityInputDeviceManager> NativeDetachAll = FieldAccess.OpenMethod<Action<UnityInputDeviceManager>>(typeof(UnityInputDeviceManager), "DetachDevices", Array.Empty<Type>());

	internal static void BeforeLegacyScan(UnityInputDeviceManager manager)
	{
		Joysticks.GetOrCreateValue(manager).Before = Names.Get(manager) ?? Array.Empty<string>();
	}

	internal static bool KeepLegacyPort(string[] before, string[] after, int number)
	{
		int num = number - 1;
		if (num < 0 || num >= before.Length || num >= after.Length)
		{
			return false;
		}
		string text = before[num];
		if (string.IsNullOrEmpty(text) || !string.Equals(text, after[num], StringComparison.Ordinal))
		{
			return false;
		}
		if (before.Length == after.Length)
		{
			return true;
		}
		int num2 = 0;
		int num3 = 0;
		string[] array = before;
		for (int i = 0; i < array.Length; i++)
		{
			if (string.Equals(array[i], text, StringComparison.Ordinal))
			{
				num2++;
			}
		}
		array = after;
		for (int i = 0; i < array.Length; i++)
		{
			if (string.Equals(array[i], text, StringComparison.Ordinal))
			{
				num3++;
			}
		}
		if (num2 != num3)
		{
			if (num2 < 2)
			{
				return num3 < 2;
			}
			return false;
		}
		return true;
	}

	internal static void DetachChangedLegacyPorts(UnityInputDeviceManager manager)
	{
		string[] array = Names.Get(manager);
		if (!Joysticks.TryGetValue(manager, out JoystickRefresh value) || array == null)
		{
			NativeDetachAll(manager);
			return;
		}
		List<InputDevice> list = LegacyDevices.Get(manager);
		InputDevice[] array2 = list.ToArray();
		foreach (InputDevice inputDevice in array2)
		{
			if (!(inputDevice is UnityInputDevice unityInputDevice) || !inputDevice.IsAttached || !KeepLegacyPort(value.Before, array, unityInputDevice.JoystickId))
			{
				list.Remove(inputDevice);
				InputManager.DetachDevice(inputDevice);
			}
		}
	}

	internal static bool PrimaryCanUse(LocalSession session, InputDevice? device)
	{
		if (device == null || device == InputDevice.Null)
		{
			return true;
		}
		HeroActions actions = session.Primary.Actions;
		if (!device.IsAttached || actions == null || actions.ExcludeDevices.Contains(device))
		{
			return false;
		}
		if (actions.Device != null && actions.Device != device)
		{
			return false;
		}
		InputDevice inputDevice = session.Lobby?.PrimaryReservation;
		if (inputDevice != null && inputDevice != device)
		{
			return false;
		}
		PartyLobby lobby = session.Lobby;
		if (lobby != null && lobby.Reserved(device))
		{
			return false;
		}
		PlayerSlot[] slots = session.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Index != 0 && (playerSlot.Requested || playerSlot.ExitPending) && playerSlot.Device == device)
			{
				return false;
			}
		}
		return true;
	}

	internal static void ClearOwnInput(PlayerSlot p)
	{
		p.Actions.ClearInputState();
		Array.Clear(p.Queue, 0, p.Queue.Length);
		p.ForceDreamRepress = true;
		p.ClearNailArtInput();
	}

	internal static bool IsNeutral(InputDevice device)
	{
		if (!device.AnyButtonIsPressed && device.LeftStick.Vector.sqrMagnitude < 0.09f)
		{
			return device.RightStick.Vector.sqrMagnitude < 0.09f;
		}
		return false;
	}

	internal static void Sync(LocalSession session)
	{
		if (!PrimaryCanUse(session, session.Input.gameController))
		{
			session.Input.gameController = InputDevice.Null;
			session.Primary.NativeController = InputDevice.Null;
		}
		PlayerSlot[] slots = session.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Index != 0 && playerSlot.Requested && playerSlot.OwnsActions && playerSlot.Device != InputDevice.Null)
			{
				CanPoll(session, playerSlot);
			}
		}
	}

	private static bool HasHeldBinding(HeroActions actions, InputDevice device)
	{
		foreach (PlayerAction action in actions.Actions)
		{
			foreach (BindingSource unfilteredBinding in action.UnfilteredBindings)
			{
				if (unfilteredBinding is DeviceBindingSource && unfilteredBinding.GetState(device))
				{
					return true;
				}
			}
		}
		return false;
	}

	internal static bool CanPoll(LocalSession session, PlayerSlot p)
	{
		InputDevice device = p.Device;
		bool flag = device == InputDevice.Null;
		bool flag2 = flag || device.IsAttached;
		if (p.ControllerAttached != flag2 || p.Actions.Device != device)
		{
			p.ControllerAttached = flag2;
			p.ControllerNeedsNeutral = !flag;
			p.Actions.Device = device;
			ClearOwnInput(p);
			if (!flag)
			{
				session.ReportFlow("input", flag2 ? "controller restored to its reserved seat" : "controller detached; seat kept available for reconnect", p.Index + 1);
			}
		}
		if (flag2 && p.ControllerNeedsNeutral && !HasHeldBinding(p.Actions, device))
		{
			p.ControllerNeedsNeutral = false;
		}
		if (flag2)
		{
			return !p.ControllerNeedsNeutral;
		}
		return false;
	}
}
