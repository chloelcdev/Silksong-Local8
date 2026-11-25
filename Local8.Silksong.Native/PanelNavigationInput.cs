using System;
using InControl;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal sealed class PanelNavigationInput
{
	private readonly MenuRepeat repeat = new MenuRepeat();

	private InputDevice? owner;

	private readonly bool[] ready = new bool[32];

	private readonly InputDevice?[] known = new InputDevice[32];

	private bool submit;

	private bool cancel;

	private bool leftPage;

	private bool rightPage;

	internal InputDevice? Owner => owner;

	internal PanelCommand Tick(bool focused, bool capture, double now, float delta)
	{
		if ((!focused | capture) || InputManager.Devices == null)
		{
			Reset();
			return default;
		}
		if (owner != null && !owner.IsAttached)
		{
			Reset();
		}
		if (owner == null)
		{
			for (int i = 0; i < InputManager.Devices.Count && i < ready.Length; i++)
			{
				InputDevice inputDevice = InputManager.Devices[i];
				if (known[i] != inputDevice)
				{
					known[i] = inputDevice;
					ready[i] = false;
				}
				if (inputDevice.IsAttached)
				{
					bool flag = Neutral(inputDevice);
					if (flag)
					{
						ready[i] = true;
					}
					if (ready[i] && !flag)
					{
						owner = inputDevice;
						break;
					}
				}
			}
		}
		if (owner == null)
		{
			return default;
		}
		return Read(owner, now, delta);
	}

	internal PanelCommand Read(InputDevice device, double now, float delta)
	{
		if (!PartyMath.Finite(now))
		{
			Reset();
			return default;
		}
		int num = Axis(device, InputControlType.DPadLeft, InputControlType.DPadRight, InputControlType.LeftStickLeft, InputControlType.LeftStickRight);
		int num2 = Axis(device, InputControlType.DPadUp, InputControlType.DPadDown, InputControlType.LeftStickUp, InputControlType.LeftStickDown);
		if (num != 0 && num2 != 0)
		{
			if (Math.Abs(device.LeftStickX.Value) > Math.Abs(device.LeftStickY.Value))
			{
				num2 = 0;
			}
			else
			{
				num = 0;
			}
		}
		int num3 = repeat.Tick((num != 0) ? num : ((num2 != 0) ? (num2 * 2) : 0), now);
		bool isPressed = device.GetControl(InputControlType.Action1).IsPressed;
		bool isPressed2 = device.GetControl(InputControlType.Action2).IsPressed;
		bool isPressed3 = device.GetControl(InputControlType.LeftBumper).IsPressed;
		bool isPressed4 = device.GetControl(InputControlType.RightBumper).IsPressed;
		float num4 = device.RightStickDown.Value - device.RightStickUp.Value;
		num4 = ((float.IsNaN(num4) || float.IsInfinity(num4) || Math.Abs(num4) <= 0.25f) ? 0f : ((float)Math.Sign(num4) * Math.Min(1f, (Math.Abs(num4) - 0.25f) / 0.75f)));
		PanelCommand result = new PanelCommand((Math.Abs(num3) == 1) ? num3 : 0, (Math.Abs(num3) == 2) ? (num3 / 2) : 0, isPressed && !submit, isPressed2 && !cancel, (isPressed4 && !rightPage) ? 1 : ((isPressed3 && !leftPage) ? (-1) : 0), (float.IsNaN(delta) || float.IsInfinity(delta)) ? 0f : (num4 * Math.Max(0f, Math.Min(0.05f, delta)) * 640f));
		submit = isPressed;
		cancel = isPressed2;
		leftPage = isPressed3;
		rightPage = isPressed4;
		return result;
	}

	private static int Axis(InputDevice d, InputControlType negative, InputControlType positive, InputControlType analogNegative, InputControlType analogPositive)
	{
		bool num = d.GetControl(negative).IsPressed || d.GetControl(analogNegative).Value > 0.6f;
		bool flag = d.GetControl(positive).IsPressed || d.GetControl(analogPositive).Value > 0.6f;
		if (num != flag)
		{
			if (!flag)
			{
				return -1;
			}
			return 1;
		}
		return 0;
	}

	internal static bool Neutral(InputDevice d)
	{
		if (Axis(d, InputControlType.DPadLeft, InputControlType.DPadRight, InputControlType.LeftStickLeft, InputControlType.LeftStickRight) == 0 && Axis(d, InputControlType.DPadUp, InputControlType.DPadDown, InputControlType.LeftStickUp, InputControlType.LeftStickDown) == 0 && !d.GetControl(InputControlType.Action1).IsPressed && !d.GetControl(InputControlType.Action2).IsPressed && !d.GetControl(InputControlType.LeftBumper).IsPressed && !d.GetControl(InputControlType.RightBumper).IsPressed && Math.Abs(d.RightStickUp.Value) < 0.6f)
		{
			return Math.Abs(d.RightStickDown.Value) < 0.6f;
		}
		return false;
	}

	internal void Reset()
	{
		owner = null;
		repeat.Reset();
		submit = (cancel = (leftPage = (rightPage = false)));
		Array.Clear(known, 0, known.Length);
		Array.Clear(ready, 0, ready.Length);
	}
}
