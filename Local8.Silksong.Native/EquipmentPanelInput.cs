using InControl;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal sealed class EquipmentPanelInput
{
	private HeroActions? actions;

	private InputDevice? device;

	private ActorHandle handle;

	private readonly MenuRepeat repeat = new MenuRepeat();

	private readonly MenuRepeat horizontal = new MenuRepeat();

	private bool keyboard;

	private bool armed;

	private bool submit;

	private bool cancel;

	private bool inspect;

	private bool left;

	private bool right;

	private bool crest;

	private bool close;

	internal bool Controller { get; private set; }

	internal static InputDevice DeviceFor(LocalSession session, PlayerSlot p)
	{
		if (p.Index != 0)
		{
			return p.Device;
		}
		InputDevice inputDevice = p.Actions?.Device;
		if (inputDevice == null)
		{
			inputDevice = p.NativeController;
		}
		if (inputDevice == null || inputDevice == InputDevice.Null || !inputDevice.IsAttached)
		{
			return InputDevice.Null;
		}
		if (p.Actions != null && p.Actions.ExcludeDevices.Contains(inputDevice))
		{
			return InputDevice.Null;
		}
		PlayerSlot[] slots = session.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			if (playerSlot.Index != 0 && playerSlot.Requested && playerSlot.Device == inputDevice)
			{
				return InputDevice.Null;
			}
		}
		return inputDevice;
	}

	internal EquipmentCommand Tick(HeroActions? source, InputDevice assigned, ActorHandle actor, bool allowKeyboard, bool focused, bool connected, double now, bool inventory = false)
	{
		if (actions != source || device != assigned || handle != actor || keyboard != allowKeyboard)
		{
			Reset();
			actions = source;
			device = assigned;
			handle = actor;
			keyboard = allowKeyboard;
		}
		if (source == null || !focused || !connected || !PartyMath.Finite(now))
		{
			Disarm();
			return default;
		}
		bool flag = Read(source.Up);
		bool flag2 = Read(source.Down);
		bool flag3 = Read(source.Left);
		bool flag4 = Read(source.Right);
		bool flag5 = Read(source.Jump) || (inventory && Read(source.MenuSubmit));
		bool flag6 = (Read(source.Attack) | Read(source.Cast)) || (inventory && Read(source.MenuCancel));
		bool flag7 = ((!inventory) ? Read(source.Dash) : (Read(source.DreamNail) || Read(source.MenuSuper)));
		bool flag8 = inventory && (Read(source.MenuExtra) || Read(source.Dash));
		bool flag9 = inventory && (Read(source.OpenInventory) || Read(source.OpenInventoryTools) || Read(source.SwipeInventoryTools));
		bool flag10 = Read(source.PaneLeft);
		bool flag11 = Read(source.PaneRight);
		if (!armed)
		{
			if (!flag && !flag2 && !flag3 && !flag4 && !flag5 && !flag6 && !flag7 && !flag8 && !flag9 && !flag10 && !flag11)
			{
				armed = true;
			}
			return default;
		}
		int direction = ((flag != flag2) ? (flag2 ? 1 : (-1)) : 0);
		int move = repeat.Tick(direction, now);
		bool flag12 = flag10 || (!inventory & flag3);
		bool flag13 = flag11 || (!inventory & flag4);
		int across = (inventory ? horizontal.Tick((flag3 != flag4) ? (flag4 ? 1 : (-1)) : 0, now) : 0);
		EquipmentCommand result = new EquipmentCommand(move, (flag12 != flag13) ? ((flag13 && !right) ? 1 : ((flag12 && !left) ? (-1) : 0)) : 0, flag5 && !submit, flag6 && !cancel, flag7 && !inspect, across, flag8 && !crest, flag9 && !close);
		submit = flag5;
		cancel = flag6;
		inspect = flag7;
		left = flag12;
		right = flag13;
		crest = flag8;
		close = flag9;
		return result;
		bool Read(PlayerAction action)
		{
			bool flag14 = Pressed(action, assigned, keyboard: false);
			bool flag15 = allowKeyboard && Pressed(action, InputDevice.Null, keyboard: true);
			if (flag14 | flag15)
			{
				Controller = flag14;
			}
			return flag14 | flag15;
		}
	}

	internal static bool Pressed(PlayerAction action, InputDevice assigned, bool keyboard)
	{
		if (!keyboard && (assigned == InputDevice.Null || !assigned.IsAttached))
		{
			return false;
		}
		foreach (BindingSource unfilteredBinding in action.UnfilteredBindings)
		{
			bool num;
			if (!keyboard)
			{
				num = unfilteredBinding is DeviceBindingSource;
			}
			else
			{
				if (unfilteredBinding is KeyBindingSource)
				{
					goto IL_005e;
				}
				if (!(unfilteredBinding is MouseBindingSource mouseBindingSource))
				{
					continue;
				}
				num = mouseBindingSource.Control != Mouse.LeftButton;
			}
			if (!num)
			{
				continue;
			}
			goto IL_005e;
			IL_005e:
			if (unfilteredBinding.GetState(assigned))
			{
				return true;
			}
		}
		return false;
	}

	private void Disarm()
	{
		armed = (submit = (cancel = (inspect = (left = (right = (crest = (close = false)))))));
		repeat.Reset();
		horizontal.Reset();
	}

	internal void Reset()
	{
		actions = null;
		device = null;
		handle = default;
		bool flag = (Controller = false);
		keyboard = flag;
		Disarm();
	}
}
