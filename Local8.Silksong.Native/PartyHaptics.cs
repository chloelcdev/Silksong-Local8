using System;
using InControl;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyHaptics : IDisposable
{
	private readonly LocalSession session;

	private readonly GamepadVibrationMixer[] mixers = new GamepadVibrationMixer[8];

	private readonly HapticOutput output = new HapticOutput();

	private readonly InputDevice?[] devices = new InputDevice[8];

	private readonly GamepadVibrationMixer.GamepadVibrationEmission.Values[] values = new GamepadVibrationMixer.GamepadVibrationEmission.Values[8];

	private PlatformVibrationHelper? helper;

	private bool failed;

	internal string LastError { get; private set; } = "";

	internal bool Active
	{
		get
		{
			if (failed || !session.Settings.PerPlayerRumble.Value || !session.Bound)
			{
				return false;
			}
			PlayerSlot[] slots = session.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				if (playerSlot.Index != 0 && playerSlot.Requested && (playerSlot.Ready || playerSlot.Initializing))
				{
					return true;
				}
			}
			return false;
		}
	}

	internal PartyHaptics(LocalSession session)
	{
		this.session = session;
		for (int i = 0; i < 8; i++)
		{
			mixers[i] = new GamepadVibrationMixer();
		}
	}

	internal VibrationMixer? SelectMixer(PlayerSlot? owner, bool targeting, bool party)
	{
		if (!party || targeting || owner == null || !owner.Requested || !session.IsCurrent(owner))
		{
			return null;
		}
		return mixers[owner.Index];
	}

	internal static InputDevice? DeviceFor(PlayerSlot[] slots, int index)
	{
		PlayerSlot playerSlot = slots[index];
		if (!playerSlot.Requested || !playerSlot.Ready || playerSlot.Suspended || playerSlot.WaitingForExit)
		{
			return null;
		}
		if (index != 0)
		{
			if (!Available(playerSlot.Device))
			{
				return null;
			}
			return playerSlot.Device;
		}
		if (Available(playerSlot.Actions.Device))
		{
			return playerSlot.Actions.Device;
		}
		InputDeviceClass lastDeviceClass = playerSlot.Actions.LastDeviceClass;
		if ((uint)(lastDeviceClass - 1) <= 1u)
		{
			return null;
		}
		if (Available(playerSlot.Actions.ActiveDevice))
		{
			return playerSlot.Actions.ActiveDevice;
		}
		if (!Available(playerSlot.NativeController))
		{
			return null;
		}
		return playerSlot.NativeController;
		bool Available(InputDevice? device)
		{
			if (device == null || device == InputDevice.Null || !device.IsAttached)
			{
				return false;
			}
			PlayerSlot[] array = slots;
			foreach (PlayerSlot playerSlot2 in array)
			{
				if (playerSlot2.Index != index && playerSlot2.Requested && playerSlot2.Device == device)
				{
					return false;
				}
			}
			return true;
		}
	}

	internal static GamepadVibrationMixer.GamepadVibrationEmission.Values Combine(GamepadVibrationMixer.GamepadVibrationEmission.Values world, GamepadVibrationMixer.GamepadVibrationEmission.Values actor, float strength)
	{
		return new GamepadVibrationMixer.GamepadVibrationEmission.Values
		{
			Small = Channel(world.Small, actor.Small),
			Large = Channel(world.Large, actor.Large)
		};
		float Channel(float a, float b)
		{
			float num = Math.Max(a, b) * strength;
			if (!float.IsNaN(num) && !(num <= 0f))
			{
				if (!(num >= 1f))
				{
					return num;
				}
				return 1f;
			}
			return 0f;
		}
	}

	internal bool TryUpdate(PlatformVibrationHelper target)
	{
		if (!Active)
		{
			Release();
			return false;
		}
		if (!(target.GetMixer() is GamepadVibrationMixer gamepadVibrationMixer))
		{
			return false;
		}
		try
		{
			if (helper != target)
			{
				output.StopAll();
				target.Destroy();
				helper = target;
			}
			float unscaledDeltaTime = Time.unscaledDeltaTime;
			gamepadVibrationMixer.Update(unscaledDeltaTime);
			bool flag = session.GameplayAllowed && VibrationManager.VibrationSetting != VibrationManager.VibrationSettings.Off;
			for (int i = 0; i < 8; i++)
			{
				GamepadVibrationMixer gamepadVibrationMixer2 = mixers[i];
				bool isPaused = gamepadVibrationMixer2.IsPaused;
				try
				{
					gamepadVibrationMixer2.IsPaused = isPaused || gamepadVibrationMixer.IsPaused || !flag || session.Slots[i].Suspended || session.Slots[i].WaitingForExit;
					gamepadVibrationMixer2.Update(unscaledDeltaTime);
				}
				finally
				{
					gamepadVibrationMixer2.IsPaused = isPaused;
				}
				devices[i] = DeviceFor(session.Slots, i);
				values[i] = (flag ? Combine(gamepadVibrationMixer.CurrentValues, gamepadVibrationMixer2.CurrentValues, session.Settings.RumbleStrength.Value) : default(GamepadVibrationMixer.GamepadVibrationEmission.Values));
			}
			output.Send(devices, values);
			return true;
		}
		catch (Exception e)
		{
			Fail(e);
			Release();
			return false;
		}
	}

	internal void StopEmissions(string? tag = null)
	{
		GamepadVibrationMixer[] array = mixers;
		foreach (GamepadVibrationMixer gamepadVibrationMixer in array)
		{
			if (tag == null)
			{
				gamepadVibrationMixer.StopAllEmissions();
			}
			else
			{
				gamepadVibrationMixer.StopAllEmissionsWithTag(tag);
			}
		}
	}

	private void Fail(Exception e)
	{
		failed = true;
		LastError = e.GetType().Name + ": " + e.Message;
		session.Status = "Vibración individual desactivada: " + LastError;
	}

	internal void Retire(PlayerSlot p)
	{
		mixers[p.Index].StopAllEmissions();
		try
		{
			output.Stop(p.Index);
		}
		catch (Exception e)
		{
			Fail(e);
			Release();
		}
	}

	internal void Release()
	{
		helper = null;
		StopEmissions();
		try
		{
			output.StopAll();
		}
		catch (Exception e)
		{
			Fail(e);
		}
	}

	public void Dispose()
	{
		Release();
	}
}
