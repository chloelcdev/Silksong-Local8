using System;
using InControl;

namespace Local8.Silksong.Native;

internal sealed class HapticOutput
{
	private readonly InputDevice?[] last = new InputDevice[8];

	private readonly bool[] silent = new bool[8];

	internal void Send(InputDevice?[] devices, GamepadVibrationMixer.GamepadVibrationEmission.Values[] values)
	{
		for (int i = 0; i < 8; i++)
		{
			if (last[i] != devices[i])
			{
				InputDevice? obj = last[i];
				last[i] = null;
				silent[i] = true;
				obj?.StopVibration();
			}
		}
		for (int j = 0; j < 8; j++)
		{
			InputDevice inputDevice = devices[j];
			if (inputDevice != null)
			{
				bool flag = last[j] != inputDevice;
				last[j] = inputDevice;
				GamepadVibrationMixer.GamepadVibrationEmission.Values values2 = values[j];
				bool flag2 = values2.Small <= 0f && values2.Large <= 0f;
				if (flag || !silent[j] || !flag2)
				{
					inputDevice.Vibrate(values2.Small, values2.Large);
				}
				silent[j] = flag2;
			}
		}
	}

	internal void Stop(int index)
	{
		InputDevice? obj = last[index];
		last[index] = null;
		silent[index] = true;
		obj?.StopVibration();
	}

	internal void StopAll()
	{
		Exception ex = null;
		for (int i = 0; i < 8; i++)
		{
			try
			{
				Stop(i);
			}
			catch (Exception ex2)
			{
				if (ex == null)
				{
					ex = ex2;
				}
			}
		}
		if (ex != null)
		{
			throw ex;
		}
	}
}
